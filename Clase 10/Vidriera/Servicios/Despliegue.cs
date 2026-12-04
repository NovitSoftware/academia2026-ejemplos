using Microsoft.EntityFrameworkCore;
using Vidriera.Agente;
using Vidriera.Comun;
using Vidriera.Datos;

namespace Vidriera.Servicios;

public sealed class Criterio
{
    /// <summary>Rollback si las respuestas correctas (juez) de la candidata caen más de estos puntos contra la estable.</summary>
    public double MaxCaidaPts { get; set; } = 10;
    /// <summary>Rollback si el p95 de la candidata supera estos segundos.</summary>
    public double P95MaxS { get; set; } = 20;
    /// <summary>Rollback si más de este porcentaje de las preguntas de la candidata terminan bloqueadas por un guardrail.</summary>
    public double MaxBloqueosPct { get; set; } = 15;
    /// <summary>Respuestas juzgadas por versión antes de decidir.</summary>
    public int MinJuzgadas { get; set; } = 8;
    public Dict Publico() => new() { ["max_caida_pts"] = MaxCaidaPts, ["p95_max_s"] = P95MaxS, ["max_bloqueos_pct"] = MaxBloqueosPct, ["min_juzgadas"] = MinJuzgadas };
}

public sealed class EstadoDespliegue
{
    public string Estable { get; set; } = "1.0.0";
    public List<string> Anteriores { get; set; } = [];
    public string? Candidata { get; set; }
    /// <summary>ninguno, sombra o canary.</summary>
    public string Modo { get; set; } = "ninguno";
    public int Porcentaje { get; set; }
    public DateTime? Desde { get; set; }
    public Criterio Criterio { get; set; } = new();
}

/// <summary>
/// Qué versión atiende cada pregunta. Estable sola; sombra (la candidata procesa una copia y no publica);
/// canary (un porcentaje del tráfico real va a la candidata, con un criterio de corte que dispara el rollback solo).
/// </summary>
public sealed class Despliegues(IServiceScopeFactory scopes, Repositorio repo, ILogger<Despliegues> log)
{
    readonly Lock l = new();
    EstadoDespliegue estado = new();

    public EstadoDespliegue Estado { get { lock (l) return Clonar(estado); } }

    static readonly System.Text.Json.JsonSerializerOptions Snake = new() { PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.SnakeCaseLower };
    /// <summary>El estado para la interfaz, con claves snake_case.</summary>
    public static Dict Publico(EstadoDespliegue e) => J.LeerObjeto(System.Text.Json.JsonSerializer.Serialize(e, Snake));

    static EstadoDespliegue Clonar(EstadoDespliegue e) => System.Text.Json.JsonSerializer.Deserialize<EstadoDespliegue>(System.Text.Json.JsonSerializer.Serialize(e))!;

    public async Task Cargar(Db db)
    {
        var json = await db.Ajuste("despliegue");
        lock (l) estado = json == null ? new EstadoDespliegue() : System.Text.Json.JsonSerializer.Deserialize<EstadoDespliegue>(json) ?? new();
    }

    async Task Guardar(Db db)
    {
        string json;
        lock (l) json = System.Text.Json.JsonSerializer.Serialize(estado);
        await db.Ajustar("despliegue", json);
    }

    /// <summary>La versión que atiende esta pregunta y, si hay sombra, la que la procesa en paralelo.</summary>
    public (string version, bool canary, string? sombra) Elegir(long preguntaId)
    {
        lock (l)
        {
            if (estado.Candidata != null && estado.Modo == "canary" && (int)(Mezclar(preguntaId) % 100) < estado.Porcentaje)
                return (estado.Candidata, true, null);
            return (estado.Estable, false, estado.Modo == "sombra" ? estado.Candidata : null);
        }
    }

    /// <summary>Reparto estable por pregunta (no aleatorio): la misma pregunta va siempre a la misma versión.</summary>
    static ulong Mezclar(long x)
    {
        var z = (ulong)x + 0x9E3779B97F4A7C15UL;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }

    /// <summary>En sombra y canary se juzga todo lo publicado (hace falta para comparar); el resto del tiempo, una muestra.</summary>
    public bool Muestrear(long id)
    {
        lock (l) return estado.Modo != "ninguno" || Mezclar(id * 31) % 100 < 25;
    }

    public async Task<EstadoDespliegue> Aplicar(Db db, Dict pedido, string actor)
    {
        var accion = pedido.Str("accion");
        string motivo;
        lock (l)
        {
            switch (accion)
            {
                case "sombra":
                case "canary":
                    var cand = pedido.Str("candidata", estado.Candidata ?? "");
                    repo.Manifiesto(cand);
                    if (cand == estado.Estable) throw new ErrorHttp(400, "La candidata no puede ser la versión estable.");
                    if (cand != estado.Candidata || estado.Modo != accion) estado.Desde = DateTime.Now;
                    estado.Candidata = cand;
                    estado.Modo = accion;
                    estado.Porcentaje = accion == "canary" ? Math.Clamp(pedido.I("porcentaje", estado.Porcentaje is > 0 ? estado.Porcentaje : 20), 1, 100) : 0;
                    motivo = accion == "sombra" ? $"{cand} en sombra: procesa una copia de cada pregunta y no publica" : $"{cand} en canary al {estado.Porcentaje} %";
                    break;
                case "promover":
                    if (estado.Candidata == null) throw new ErrorHttp(400, "No hay una versión candidata.");
                    motivo = $"{estado.Candidata} pasa a estable (antes {estado.Estable})" + (pedido.Str("nota") is { Length: > 0 } n ? $". {n}" : "");
                    estado.Anteriores.Add(estado.Estable);
                    estado.Estable = estado.Candidata;
                    estado.Candidata = null; estado.Modo = "ninguno"; estado.Porcentaje = 0; estado.Desde = DateTime.Now;
                    break;
                case "rollback":
                    if (estado.Candidata != null)
                    {
                        motivo = $"Se retira {estado.Candidata}: todo el tráfico vuelve a {estado.Estable}";
                        estado.Candidata = null; estado.Modo = "ninguno"; estado.Porcentaje = 0; estado.Desde = DateTime.Now;
                    }
                    else if (estado.Anteriores.Count > 0)
                    {
                        var previa = estado.Anteriores[^1];
                        estado.Anteriores.RemoveAt(estado.Anteriores.Count - 1);
                        motivo = $"Rollback de {estado.Estable} a {previa}";
                        estado.Estable = previa; estado.Desde = DateTime.Now;
                    }
                    else throw new ErrorHttp(400, "No hay una versión anterior a la que volver.");
                    break;
                case "criterio":
                    var c = pedido.O("criterio") ?? [];
                    estado.Criterio = new Criterio
                    {
                        MaxCaidaPts = c.D("max_caida_pts", estado.Criterio.MaxCaidaPts), P95MaxS = c.D("p95_max_s", estado.Criterio.P95MaxS),
                        MaxBloqueosPct = c.D("max_bloqueos_pct", estado.Criterio.MaxBloqueosPct), MinJuzgadas = c.I("min_juzgadas", estado.Criterio.MinJuzgadas),
                    };
                    motivo = $"Criterio de corte: caída de correctas > {estado.Criterio.MaxCaidaPts} pts, p95 > {estado.Criterio.P95MaxS} s o bloqueos > {estado.Criterio.MaxBloqueosPct} %, con {estado.Criterio.MinJuzgadas} juzgadas por versión";
                    break;
                default: throw new ErrorHttp(400, $"Acción desconocida: {accion}");
            }
        }
        await Registrar(db, accion, motivo, actor, null);
        return Estado;
    }

    async Task Registrar(Db db, string tipo, string motivo, string actor, Dict? metricas)
    {
        var e = Estado;
        db.Despliegues.Add(new EventoDespliegue { Tipo = tipo, Estable = e.Estable, Candidata = e.Candidata, Porcentaje = e.Porcentaje, Motivo = motivo, Actor = actor, MetricasJson = metricas == null ? null : J.Serializar(metricas) });
        db.Auditoria.Add(new Auditoria { Actor = actor, Accion = "despliegue_" + tipo, Objeto = "vidriera-preguntas", Detalle = motivo });
        await Guardar(db);
        log.LogWarning("Despliegue · {Tipo}: {Motivo}", tipo, motivo);
    }

    /// <summary>Evalúa el criterio de corte del canary. Si se cumple, vuelve todo el tráfico a la estable.</summary>
    public async Task<string?> Vigilar(Db db)
    {
        var e = Estado;
        if (e.Modo != "canary" || e.Candidata == null || e.Desde == null) return null;
        var est = await Metricas.De(db, e.Estable, e.Desde.Value);
        var can = await Metricas.De(db, e.Candidata, e.Desde.Value);
        var c = e.Criterio;
        string? motivo = null;
        if (can.I("juzgadas") >= c.MinJuzgadas && est.I("juzgadas") >= c.MinJuzgadas && est.Dn("pct_correctas") is double pe && can.Dn("pct_correctas") is double pc && pe - pc > c.MaxCaidaPts)
            motivo = $"Respuestas correctas: {pc:0} % en {e.Candidata} contra {pe:0} % en {e.Estable} (caída de {pe - pc:0} pts > {c.MaxCaidaPts} pts)";
        else if (can.I("preguntas") >= c.MinJuzgadas && can.Dn("p95_s") is double p95 && p95 > c.P95MaxS)
            motivo = $"p95 de {e.Candidata}: {p95:0.0} s > {c.P95MaxS} s";
        else if (can.I("preguntas") >= c.MinJuzgadas && can.Dn("pct_bloqueadas") is double pb && pb > c.MaxBloqueosPct)
            motivo = $"Respuestas frenadas por el guardrail de salida en {e.Candidata}: {pb:0} % > {c.MaxBloqueosPct} %";
        if (motivo == null) return null;
        var candidata = e.Candidata;
        lock (l) { estado.Candidata = null; estado.Modo = "ninguno"; estado.Porcentaje = 0; estado.Desde = DateTime.Now; }
        await Registrar(db, "rollback_automatico", $"Se retiró {candidata}. {motivo}", "monitor de canary", new Dict { ["estable"] = est, ["candidata"] = can });
        return motivo;
    }
}

/// <summary>Cada 15 s revisa el criterio de corte del canary.</summary>
public sealed class MonitorCanary(IServiceScopeFactory scopes, Despliegues despliegues, ILogger<MonitorCanary> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(15), ct);
                await using var scope = scopes.CreateAsyncScope();
                await despliegues.Vigilar(scope.ServiceProvider.GetRequiredService<Db>());
            }
            catch (OperationCanceledException) { }
            catch (Exception e) { log.LogError("Monitor de canary: {Error}", e.Message); }
        }
    }
}

/// <summary>Las métricas de producción de una versión en una ventana: lo que se compara en el canary y en el tablero.</summary>
public static class Metricas
{
    public static async Task<Dict> De(Db db, string version, DateTime desde, string rol = "produccion")
    {
        var ejs = await db.Ejecuciones.AsNoTracking().Where(e => e.Version == version && e.Rol == rol && e.Inicio >= desde)
            .Select(e => new { e.Id, e.PreguntaId, e.Decision, e.Motivo, e.Ms, e.CostoUsd, e.Fallback, e.JuezOk, e.LlamadasModelo, e.LlamadasTools, e.TokensEntrada, e.TokensSalida }).ToListAsync();
        var ids = ejs.Select(e => e.Id).ToHashSet();
        var feedback = rol == "produccion"
            ? await db.Preguntas.AsNoTracking().Where(p => p.EjecucionId != null && p.Feedback != null && p.Creada >= desde.AddMinutes(-1)).Select(p => new { p.EjecucionId, p.Feedback }).ToListAsync()
            : [];
        feedback = feedback.Where(f => ids.Contains(f.EjecucionId!.Value)).ToList();
        var n = ejs.Count;
        // Solo cuenta el guardrail de salida: el de entrada frena la pregunta antes del modelo, así que no depende de la versión.
        var bloqueadas = ejs.Count(e => e.Decision == "bloqueada" && e.Motivo != null && e.Motivo.StartsWith("Guardrail de salida"));
        var respondidas = ejs.Count(e => e.Decision == "respondida");
        var juzgadas = ejs.Where(e => e.JuezOk != null).ToList();
        var correctas = juzgadas.Count(e => e.JuezOk == true);
        var tiempos = ejs.Select(e => e.Ms / 1000.0).Order().ToList();
        var costo = ejs.Sum(e => e.CostoUsd);
        double? Pct(int a, int b) => b == 0 ? null : Math.Round(100.0 * a / b, 1);
        // Correctas estimadas sobre todas las respondidas (el juez ve una muestra fuera del canary).
        var tasa = juzgadas.Count == 0 ? (double?)null : (double)correctas / juzgadas.Count;
        double? costoPorCorrecta = tasa is > 0 && respondidas > 0 ? costo / (respondidas * tasa.Value) : null;
        var editadas = feedback.Count(f => f.Feedback == "editada");
        var borradas = feedback.Count(f => f.Feedback == "borrada");
        return new Dict
        {
            ["version"] = version, ["preguntas"] = n, ["respondidas"] = respondidas,
            ["derivadas"] = ejs.Count(e => e.Decision == "derivada"), ["bloqueadas"] = bloqueadas, ["errores"] = ejs.Count(e => e.Decision == "error"),
            ["pct_respondidas"] = Pct(respondidas, n), ["pct_derivadas"] = Pct(ejs.Count(e => e.Decision == "derivada"), n), ["pct_bloqueadas"] = Pct(bloqueadas, n),
            ["juzgadas"] = juzgadas.Count, ["correctas"] = correctas, ["pct_correctas"] = Pct(correctas, juzgadas.Count),
            ["con_feedback"] = feedback.Count, ["editadas"] = editadas, ["borradas"] = borradas, ["pct_corregidas"] = Pct(editadas + borradas, feedback.Count),
            ["p50_s"] = Percentil(tiempos, 0.5), ["p95_s"] = Percentil(tiempos, 0.95),
            ["costo_usd"] = Math.Round(costo, 6), ["costo_por_pregunta"] = n == 0 ? null : Math.Round(costo / n, 6), ["costo_por_correcta"] = costoPorCorrecta == null ? null : Math.Round(costoPorCorrecta.Value, 6),
            ["pct_fallback"] = Pct(ejs.Count(e => e.Fallback), n),
            ["pasos_medios"] = n == 0 ? null : Math.Round(ejs.Average(e => e.LlamadasModelo + e.LlamadasTools), 1),
            ["tokens_medios"] = n == 0 ? null : Math.Round(ejs.Average(e => e.TokensEntrada + e.TokensSalida)),
        };
    }

    public static double? Percentil(List<double> ordenados, double p)
    {
        if (ordenados.Count == 0) return null;
        var i = (int)Math.Ceiling(p * ordenados.Count) - 1;
        return Math.Round(ordenados[Math.Clamp(i, 0, ordenados.Count - 1)], 2);
    }
}
