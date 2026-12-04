using System.Diagnostics;
using System.Threading.RateLimiting;
using Vidriera.Comun;

namespace Vidriera.Agente;

/// <summary>Circuit breaker por proveedor de la nube: tras N fallas seguidas se abre y, mientras está abierto, ni se intenta.</summary>
public sealed class Breaker
{
    public int Umbral { get; init; } = 3;
    public TimeSpan Abierto { get; init; } = TimeSpan.FromSeconds(60);
    int fallas;
    DateTime? hasta;
    readonly Lock l = new();

    public string Estado { get { lock (l) return hasta is { } h ? (DateTime.Now < h ? "abierto" : "semiabierto") : "cerrado"; } }
    public int Fallas { get { lock (l) return fallas; } }
    public DateTime? Hasta { get { lock (l) return hasta; } }
    public bool DejaPasar() => Estado != "abierto";
    public void Exito() { lock (l) { fallas = 0; hasta = null; } }
    public bool Falla()
    {
        lock (l)
        {
            fallas++;
            var semi = hasta != null && DateTime.Now >= hasta;
            if (semi || fallas >= Umbral) { hasta = DateTime.Now + Abierto; return true; }
            return false;
        }
    }
    public void Reiniciar() { lock (l) { fallas = 0; hasta = null; } }
}

/// <summary>La cadena de modelos de una ejecución: el principal y los fallbacks. Si se cae a un fallback, se queda ahí hasta el final.</summary>
public sealed class Cadena(List<ModeloRef> modelos)
{
    public List<ModeloRef> Modelos { get; } = modelos;
    public int Indice { get; set; }
    public string? MotivoFallback { get; set; }
    public bool Fallback => Indice > 0;
    public ModeloRef Actual => Modelos[Math.Min(Indice, Modelos.Count - 1)];
}

public sealed record Llamada(Dict Datos, ModeloRef Modelo, bool Fallback, long Ms, double Costo, int Redacciones)
{
    public string Texto => Datos.Str("texto");
    public long Entrada => (long)Datos.D("tokens_entrada");
    public long Salida => (long)Datos.D("tokens_salida");
    public long Cache => (long)Datos.D("tokens_cache");
}

/// <summary>
/// Llama a los modelos de un manifiesto en orden. Hacia la nube: interruptor, breaker, DLP (los datos personales del comprador
/// se reemplazan por marcadores) y reintentos con backoff y jitter. Cada intento es un span "chat" con las convenciones gen_ai.*.
/// </summary>
public sealed class Router(Repositorio repo, ILogger<Router> log)
{
    /// <summary>Un breaker por modelo de la nube: si se cae el juez, el agente sigue (bulkhead).</summary>
    public Dictionary<string, Breaker> Breakers { get; } = [];
    Breaker BreakerDe(string modelo) { lock (Breakers) return Breakers.TryGetValue(modelo, out var b) ? b : Breakers[modelo] = new Breaker(); }

    /// <summary>
    /// Cuota propia hacia NVIDIA, debajo del límite de la cuenta (unos 40 pedidos por minuto): el agente y el juez tienen
    /// cupos separados, así una evaluación o el juez no le quitan capacidad a las respuestas. Si no hay cupo, se espera.
    /// </summary>
    public Dictionary<string, (int limite, RateLimiter limitador)> Cuotas { get; } = new()
    {
        ["agente"] = (30, Limitador(30)),
        ["juez"] = (6, Limitador(6)),
    };
    static RateLimiter Limitador(int porMinuto) => new SlidingWindowRateLimiter(new SlidingWindowRateLimiterOptions
    {
        PermitLimit = porMinuto, Window = TimeSpan.FromMinutes(1), SegmentsPerWindow = 12, QueueLimit = 500, QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
    });
    /// <summary>Interruptor de Operación → Proveedores: apagarlo fuerza el fallback, como si NVIDIA no estuviera.</summary>
    public volatile bool NvidiaActivo = true;
    static readonly Cliente cliente = Cliente.Instancia;

    public async Task<Llamada> Chat(Cadena cadena, List<Dict> mensajes, List<Dict>? tools, double temperatura, int maxTokens, Dict? esquema,
        string version, CancellationToken ct)
    {
        Exception? ultimo = null;
        for (; cadena.Indice < cadena.Modelos.Count; cadena.Indice++)
        {
            var m = cadena.Modelos[cadena.Indice];
            string? motivo = null;
            if (!m.Local)
            {
                var prov = cliente.Proveedor(m.Proveedor);
                if (!NvidiaActivo) motivo = "NVIDIA desactivado desde Operación";
                else if (!prov.TieneClave) motivo = "NVIDIA sin clave configurada";
                else if (!BreakerDe(m.Modelo).DejaPasar()) motivo = $"circuit breaker de {m.Modelo} abierto hasta las {BreakerDe(m.Modelo).Hasta:HH:mm:ss}";
            }
            if (motivo == null)
            {
                var intentos = m.Local ? 1 : 3;
                for (var intento = 1; intento <= intentos; intento++)
                {
                    try { return await Una(m, cadena, mensajes, tools, temperatura, maxTokens, esquema, version, intento, ct); }
                    catch (ErrorProveedor e)
                    {
                        ultimo = e;
                        motivo = e.Message;
                        if (m.Local) break;
                        if (e.Estado == 401) { motivo = "NVIDIA rechazó la clave (401)"; break; }
                        // 429 es falta de cuota, no una caída: se reintenta con backoff pero no abre el breaker.
                        var br = BreakerDe(m.Modelo);
                        if (e.Estado != 429 && br.Falla()) log.LogWarning("Se abrió el circuit breaker de {Modelo}: {Error}", m.Modelo, e.Message);
                        // 4xx (salvo 408 y 429) no se reintenta: el pedido está mal y va a fallar igual.
                        if (e.Estado is >= 400 and < 500 and not 408 and not 429 || !br.DejaPasar() || intento == intentos) break;
                        var espera = Random.Shared.Next(0, Math.Min(4000, 400 * (1 << intento)) + 1);  // backoff exponencial con jitter completo
                        await Task.Delay(espera, ct);
                    }
                }
            }
            if (cadena.Indice + 1 < cadena.Modelos.Count)
            {
                cadena.MotivoFallback ??= motivo;
                Tel.Fallbacks.Add(1, Tel.Etiquetas(("vidriera.version", version), ("gen_ai.request.model", m.Modelo)));
                Activity.Current?.AddEvent(new ActivityEvent("fallback", tags: new ActivityTagsCollection { ["desde"] = m.ToString(), ["motivo"] = motivo }));
                log.LogWarning("Fallback desde {Modelo}: {Motivo}", m, motivo);
            }
            else ultimo ??= new Exception(motivo);
        }
        cadena.Indice = cadena.Modelos.Count - 1;
        throw new Exception("Ningún modelo pudo responder: " + ultimo?.Message, ultimo);
    }

    async Task<Llamada> Una(ModeloRef m, Cadena cadena, List<Dict> mensajes, List<Dict>? tools, double temperatura, int maxTokens, Dict? esquema,
        string version, int intento, CancellationToken ct)
    {
        using var span = Tel.Fuente.StartActivity($"chat {m.Modelo}", ActivityKind.Client);
        span?.SetTag("gen_ai.operation.name", "chat");
        span?.SetTag("gen_ai.provider.name", m.Proveedor);
        span?.SetTag("gen_ai.request.model", m.Modelo);
        span?.SetTag("gen_ai.request.temperature", temperatura);
        span?.SetTag("gen_ai.request.max_tokens", maxTokens);
        span?.SetTag("vidriera.version", version);
        span?.SetTag("vidriera.fallback", cadena.Indice > 0);
        if (intento > 1) span?.SetTag("vidriera.intento", intento);

        // DLP: a la nube no salen los datos personales que el comprador haya escrito.
        var redacciones = 0;
        var envio = mensajes;
        if (!m.Local)
        {
            envio = mensajes.Select(x =>
            {
                if (x.Str("role") != "user") return x;
                var (t, n) = Guardrails.Redactar(x.Str("content"));
                redacciones += n;
                return new Dict(x) { ["content"] = t };
            }).ToList();
            span?.SetTag("vidriera.dlp.redacciones", redacciones);
            if (redacciones > 0) Tel.Guardrails.Add(redacciones, Tel.Etiquetas(("tipo", "dlp_redaccion"), ("vidriera.version", version)));
        }

        if (!m.Local)
        {
            var (_, limitador) = Cuotas[version == "juez" ? "juez" : "agente"];
            var espera = Stopwatch.StartNew();
            using var permiso = await limitador.AcquireAsync(1, ct);
            if (espera.ElapsedMilliseconds > 50) span?.SetTag("vidriera.cuota.espera_ms", espera.ElapsedMilliseconds);
        }
        var reloj = Stopwatch.StartNew();
        var etiquetas = Tel.Etiquetas(("gen_ai.operation.name", "chat"), ("gen_ai.provider.name", m.Proveedor), ("gen_ai.request.model", m.Modelo), ("vidriera.version", version));
        try
        {
            var r = await cliente.Completar(new Pedido
            {
                Proveedor = cliente.Proveedor(m.Proveedor), Modelo = m.Modelo, Mensajes = envio, Tools = tools, Temperatura = temperatura,
                MaxTokens = maxTokens, Esquema = esquema, TimeoutS = m.Local ? 120 : 15,
            });
            if (!m.Local) BreakerDe(m.Modelo).Exito();
            var ms = reloj.ElapsedMilliseconds;
            var ll = new Llamada(r, m, cadena.Indice > 0, ms, 0, redacciones);
            var costo = repo.Costo(m.Modelo, ll.Entrada, ll.Salida, ll.Cache);
            span?.SetTag("gen_ai.response.model", r.Str("respondio"));
            span?.SetTag("gen_ai.usage.input_tokens", ll.Entrada);
            span?.SetTag("gen_ai.usage.output_tokens", ll.Salida);
            if (ll.Cache > 0) span?.SetTag("gen_ai.usage.cache_read.input_tokens", ll.Cache);
            span?.SetTag("gen_ai.response.finish_reasons", new[] { r.Str("finish_reason") });
            span?.SetTag("vidriera.costo_usd", costo);
            Tel.Tokens.Record(ll.Entrada, Con(etiquetas, ("gen_ai.token.type", "input")));
            Tel.Tokens.Record(ll.Salida, Con(etiquetas, ("gen_ai.token.type", "output")));
            Tel.DuracionLlamada.Record(ms / 1000.0, etiquetas);
            if (costo > 0) Tel.Costo.Add(costo, Tel.Etiquetas(("vidriera.version", version), ("gen_ai.request.model", m.Modelo)));
            return ll with { Costo = costo };
        }
        catch (ErrorProveedor e)
        {
            span?.SetStatus(ActivityStatusCode.Error, e.Message);
            span?.SetTag("error.type", e.Estado switch { 401 => "unauthorized", 408 => "timeout", 429 => "rate_limited", >= 500 => "server_error", _ => e.Estado.ToString() });
            Tel.DuracionLlamada.Record(reloj.ElapsedMilliseconds / 1000.0, Con(etiquetas, ("error.type", e.Estado.ToString())));
            throw;
        }
    }

    static TagList Con(TagList t, (string k, object? v) extra)
    {
        var n = t;
        n.Add(extra.k, extra.v);
        return n;
    }
}
