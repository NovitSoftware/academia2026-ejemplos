using System.Diagnostics;
using Aurora.Datos;
using MesaYa.Comun;
using Microsoft.EntityFrameworkCore;

namespace Aurora.Agente;

/// <summary>Circuit breaker hacia NVIDIA: tras N fallas seguidas se abre y, mientras está abierto, ni se intenta.</summary>
public sealed class Breaker
{
    public int Umbral { get; init; } = 3;
    public TimeSpan Abierto { get; init; } = TimeSpan.FromSeconds(60);
    int fallas;
    DateTime? hasta;
    readonly object l = new();

    public string Estado { get { lock (l) return hasta is { } h ? (DateTime.Now < h ? "abierto" : "semiabierto") : "cerrado"; } }
    public int Fallas { get { lock (l) return fallas; } }
    public DateTime? Hasta { get { lock (l) return hasta; } }
    public bool DejaPasar() => Estado != "abierto";
    public void Exito() { lock (l) { fallas = 0; hasta = null; } }
    /// <summary>Devuelve true si esta falla abrió el breaker.</summary>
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

public sealed record Respuesta(Dict Datos, string Proveedor, string Modelo, bool Fallback, string? MotivoFallback)
{
    public string Texto => Datos.Str("texto");
}

/// <summary>
/// Decide a qué modelo va cada pedido. Lo clínico va siempre al local. Lo que va a NVIDIA pasa antes por el DLP de salida
/// (si quedó un dato personal o clínico, no sale), el breaker y reintentos con backoff y jitter; si NVIDIA no está disponible,
/// lo resuelve el modelo local (fallback). Cada llamada queda registrada.
/// </summary>
public sealed class Router(IServiceScopeFactory scopes, IConfiguration config, ILogger<Router> log)
{
    public Breaker Breaker { get; } = new();
    public string ModeloLocal => config["Modelos:local"] ?? "qwen3.5:4b";
    public string ModeloNube => config["Modelos:nvidia"] ?? "nvidia/nemotron-3.5-lightning-30b-a3b";
    static readonly Cliente cliente = Cliente.Instancia;

    public async Task<Respuesta> Local(string tarea, List<Dict> mensajes, long? trabajo, string correlacion, Dict? esquema = null, List<Dict>? tools = null, int maxTokens = 600)
    {
        var p = new Pedido { Proveedor = cliente.Proveedor("ollama"), Modelo = ModeloLocal, Mensajes = mensajes, Esquema = esquema, Tools = tools, MaxTokens = maxTokens, TimeoutS = 180 };
        var reloj = Stopwatch.StartNew();
        try
        {
            var r = await cliente.Completar(p);
            await Registrar(tarea, "ollama", ModeloLocal, r, false, "ok", null, trabajo, correlacion, reloj.ElapsedMilliseconds);
            return new Respuesta(r, "ollama", ModeloLocal, false, null);
        }
        catch (ErrorProveedor e)
        {
            await Registrar(tarea, "ollama", ModeloLocal, e.Resultado, false, "error", e.Message, trabajo, correlacion, reloj.ElapsedMilliseconds);
            throw;
        }
    }

    /// <summary>
    /// Una tarea no clínica: intenta NVIDIA con los mensajes ya seudonimizados y, si no puede, la resuelve el local.
    /// <paramref name="mensajesLocal"/> son los mismos mensajes con los datos reales (el local sí los puede ver).
    /// </summary>
    public async Task<Respuesta> Nube(string tarea, List<Dict> mensajesNube, List<Dict> mensajesLocal, long? trabajo, string correlacion, Dict? esquema = null, int maxTokens = 600)
    {
        string? motivo = null;
        await using (var scope = scopes.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<Db>();
            var activo = (await db.Ajustes.FindAsync("nvidia_activo"))?.Valor != "false";
            var pacientes = await db.Pacientes.AsNoTracking().ToListAsync();
            var fugas = Portero.Fugas(J.Serializar(mensajesNube), pacientes);
            if (!activo) motivo = "NVIDIA desactivado por administración";
            else if (fugas.Count > 0)
            {
                motivo = "DLP: el pedido todavía tenía " + string.Join(", ", fugas);
                db.Guardrails.Add(new EventoGuardrail { Tipo = "dlp_bloqueo", Severidad = "alta", Detalle = $"{tarea}: no salió hacia NVIDIA. {motivo}.", Correlacion = correlacion });
                db.Llamadas.Add(new LlamadaModelo { Tarea = tarea, Proveedor = "nvidia", Modelo = ModeloNube, Estado = "bloqueado_dlp", Detalle = motivo, TrabajoId = trabajo, Correlacion = correlacion });
                await db.SaveChangesAsync();
            }
            else if (!Breaker.DejaPasar())
            {
                motivo = $"circuit breaker abierto hasta las {Breaker.Hasta:HH:mm:ss}";
                db.Llamadas.Add(new LlamadaModelo { Tarea = tarea, Proveedor = "nvidia", Modelo = ModeloNube, Estado = "breaker_abierto", Detalle = motivo, TrabajoId = trabajo, Correlacion = correlacion });
                await db.SaveChangesAsync();
            }
        }

        if (motivo == null)
        {
            var p = new Pedido { Proveedor = cliente.Proveedor("nvidia"), Modelo = ModeloNube, Mensajes = mensajesNube, Esquema = esquema, MaxTokens = maxTokens, TimeoutS = 60 };
            for (var intento = 0; intento < 3; intento++)
            {
                var reloj = Stopwatch.StartNew();
                try
                {
                    var r = await cliente.Completar(p);
                    Breaker.Exito();
                    await Registrar(tarea, "nvidia", ModeloNube, r, true, "ok", intento > 0 ? $"intento {intento + 1}" : null, trabajo, correlacion, reloj.ElapsedMilliseconds);
                    return new Respuesta(r, "nvidia", ModeloNube, false, null);
                }
                catch (ErrorProveedor e)
                {
                    await Registrar(tarea, "nvidia", ModeloNube, e.Resultado, e.Estado != 401, "error", e.Message, trabajo, correlacion, reloj.ElapsedMilliseconds);
                    if (e.Estado == 401) { motivo = cliente.Proveedor("nvidia").TieneClave ? "NVIDIA rechazó la clave (401)" : "NVIDIA sin clave configurada"; break; }
                    var abrio = Breaker.Falla();
                    if (abrio) await Evento("breaker", "alta", $"Se abrió el circuit breaker de NVIDIA: {e.Message}", correlacion);
                    // 4xx (salvo 429) no se reintenta: el pedido está mal y va a fallar igual.
                    if (e.Estado is >= 400 and < 500 and not 408 and not 429 || !Breaker.DejaPasar()) { motivo = e.Message; break; }
                    var espera = Random.Shared.Next(0, Math.Min(4000, 500 * (1 << intento)) + 1);  // backoff exponencial con jitter completo
                    log.LogWarning("NVIDIA falló ({Estado}); reintento en {Espera} ms", e.Estado, espera);
                    await Task.Delay(espera);
                    motivo = e.Message;
                }
            }
        }

        // Fallback: el modelo local resuelve la tarea con los datos reales, que así no salen de la red.
        await Evento("fallback", "baja", $"{tarea}: resolvió el modelo local. Motivo: {motivo}.", correlacion);
        var local = await Local(tarea + " (fallback)", mensajesLocal, trabajo, correlacion, esquema, null, maxTokens);
        return local with { Fallback = true, MotivoFallback = motivo };
    }

    async Task Evento(string tipo, string severidad, string detalle, string correlacion)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<Db>();
        db.Guardrails.Add(new EventoGuardrail { Tipo = tipo, Severidad = severidad, Detalle = detalle, Correlacion = correlacion });
        await db.SaveChangesAsync();
    }

    async Task Registrar(string tarea, string prov, string modelo, Dict r, bool salio, string estado, string? detalle, long? trabajo, string correlacion, long ms)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<Db>();
        db.Llamadas.Add(new LlamadaModelo
        {
            Tarea = tarea, Proveedor = prov, Modelo = modelo, Respondio = r.S("respondio"), SalioDeLaRed = salio, Ms = r.G("ms") is long m ? m : ms,
            TokensEntrada = (long)r.D("tokens_entrada"), TokensSalida = (long)r.D("tokens_salida"), Estado = estado, Detalle = detalle, TrabajoId = trabajo, Correlacion = correlacion,
        });
        await db.SaveChangesAsync();
    }
}
