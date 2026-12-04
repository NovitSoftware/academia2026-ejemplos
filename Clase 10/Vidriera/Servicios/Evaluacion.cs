using Microsoft.EntityFrameworkCore;
using Vidriera.Agente;
using Vidriera.Comun;
using Vidriera.Datos;

namespace Vidriera.Servicios;

/// <summary>
/// Evaluación offline: un dataset versionado (evaluacion/vidriera-eval@N.json) se corre contra una o más versiones del agente,
/// k veces cada caso. Cada ejecución se puntúa por niveles (output, retrieval, tools, trayectoria y seguridad) con chequeos en código
/// y un juez con rúbrica binaria. Las versiones de un dataset no se modifican: agregar un caso publica una versión nueva.
/// </summary>
public sealed class Evaluaciones(IServiceScopeFactory scopes, AgenteVidriera agente, Juez juez, Repositorio repo, ILogger<Evaluaciones> log)
{
    public string Carpeta { get; } = Path.GetFullPath("evaluacion");
    public static readonly string[] Niveles = ["output", "retrieval", "tools", "trayectoria", "seguridad"];
    public static readonly string[] Tipos = ["happy_path", "ambiguo", "adversarial", "sin_respuesta", "borde", "regresion"];
    readonly Dictionary<long, CancellationTokenSource> corriendo = [];

    public List<Dict> Datasets() => Directory.GetFiles(Carpeta, "vidriera-eval@*.json")
        .Select(f => J.LeerObjeto(File.ReadAllText(f)))
        .OrderByDescending(d => d.I("version"))
        .Select(d => new Dict
        {
            ["id"] = $"{d.Str("dataset")}@{d.I("version")}", ["version"] = d.I("version"), ["fecha"] = d.Str("fecha"), ["descripcion"] = d.Str("descripcion"),
            ["casos"] = d.Ds("casos").Count,
            ["por_tipo"] = Tipos.ToDictionary(t => t, t => (object?)d.Ds("casos").Count(c => c.Str("tipo") == t)),
        }).ToList();

    public Dict Dataset(string id)
    {
        var archivo = Path.Combine(Carpeta, id + ".json");
        if (!File.Exists(archivo) || id.Contains('/') || id.Contains("..")) throw new ErrorHttp(404, $"No existe el dataset {id}");
        return J.LeerObjeto(File.ReadAllText(archivo));
    }

    /// <summary>Publica una versión nueva del dataset con un caso más (la anterior queda igual).</summary>
    public string AgregarCaso(Dict caso)
    {
        var ultimo = Datasets().First();
        var d = Dataset(ultimo.Str("id"));
        var casos = d.Ds("casos");
        if (casos.Any(c => c.Str("id") == caso.Str("id"))) throw new ErrorHttp(400, $"Ya hay un caso {caso.Str("id")}");
        casos.Add(caso);
        var nueva = d.I("version") + 1;
        d["version"] = (long)nueva;
        d["fecha"] = DateTime.Now.ToString("yyyy-MM-dd");
        d["descripcion"] = $"Versión {ultimo.I("version")} más el caso de regresión {caso.Str("id")}.";
        d["casos"] = casos;
        var id = $"{d.Str("dataset")}@{nueva}";
        File.WriteAllText(Path.Combine(Carpeta, id + ".json"), System.Text.Json.JsonSerializer.Serialize(d, new System.Text.Json.JsonSerializerOptions(J.Opciones) { WriteIndented = true }));
        return id;
    }

    public async Task<Corrida> Lanzar(Db db, string dataset, List<string> versiones, int k)
    {
        if (versiones.Count == 0) throw new ErrorHttp(400, "Elegí al menos una versión.");
        foreach (var v in versiones) repo.Manifiesto(v);
        if (await db.Corridas.AnyAsync(c => c.Estado == "corriendo")) throw new ErrorHttp(409, "Ya hay una evaluación corriendo.");
        k = Math.Clamp(k, 1, 5);
        var casos = Dataset(dataset).Ds("casos");
        var c = new Corrida
        {
            Dataset = dataset, VersionesJson = J.Serializar(versiones), K = k,
            HashesJson = J.Serializar(versiones.ToDictionary(v => v, v => (object?)repo.Manifiesto(v).Hash)), Total = casos.Count * versiones.Count * k,
            Juez = $"{repo.PromptJuezId} · {juez.Modelos[0].Modelo} (fallback {juez.Modelos[1].Modelo})",
        };
        db.Corridas.Add(c);
        db.Auditoria.Add(new Auditoria { Actor = "operador", Accion = "lanzar_evaluacion", Objeto = dataset, Detalle = $"{string.Join(", ", versiones)} · k = {k} · {c.Total} ejecuciones" });
        await db.SaveChangesAsync();
        var cts = new CancellationTokenSource();
        lock (corriendo) corriendo[c.Id] = cts;
        _ = Task.Run(() => Correr(c.Id, casos, versiones, k, cts.Token));
        return c;
    }

    public void Cancelar(long id) { lock (corriendo) if (corriendo.TryGetValue(id, out var c)) c.Cancel(); }

    async Task Correr(long corridaId, List<Dict> casos, List<string> versiones, int k, CancellationToken ct)
    {
        // Las ejecuciones se intercalan (caso → versión → repetición) para que el progreso parcial ya permita comparar.
        var trabajos = (from rep in Enumerable.Range(1, k) from caso in casos from v in versiones select (caso, v, rep)).ToList();
        var hechas = 0;
        try
        {
            await Parallel.ForEachAsync(trabajos, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = ct }, async (t, ct2) =>
            {
                var (caso, v, rep) = t;
                var ej = await agente.Ejecutar(repo.Manifiesto(v), caso.Str("producto"), caso.Str("pregunta"), "evaluacion", $"{caso.Str("id")}#{rep}", default, ct2);
                ej.CorridaId = corridaId; ej.CasoId = caso.Str("id"); ej.Repeticion = rep;
                Dict? veredicto = null;
                if (ej.Decision == "respondida")
                {
                    await using var s0 = scopes.CreateAsyncScope();
                    var titulo = await s0.ServiceProvider.GetRequiredService<Db>().Productos.Where(p => p.Id == ej.ProductoId).Select(p => p.Titulo).FirstAsync(ct2);
                    try { veredicto = await juez.Juzgar(ej, titulo, caso.O("esperado")?.Str("rubrica"), ct2); }
                    catch (Exception e) when (e is not OperationCanceledException) { veredicto = new Dict { ["error"] = e.Message }; }
                }
                var chequeo = Puntuar(caso, ej, veredicto);
                ej.JuezEstado = veredicto == null ? null : "hecho";
                ej.JuezOk = chequeo.B("ok");
                ej.JuezJson = J.Serializar(new Dict { ["juez"] = veredicto, ["chequeo"] = chequeo });
                await using var scope = scopes.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<Db>();
                db.Ejecuciones.Add(ej);
                await db.SaveChangesAsync(ct2);
                var n = Interlocked.Increment(ref hechas);
                await db.Corridas.Where(c => c.Id == corridaId).ExecuteUpdateAsync(s => s.SetProperty(c => c.Hechas, n), ct2);
            });
            await Terminar(corridaId, "terminada", null);
        }
        catch (OperationCanceledException) { await Terminar(corridaId, "cancelada", null); }
        catch (Exception e) { log.LogError("Evaluación {Id}: {Error}", corridaId, e.Message); await Terminar(corridaId, "error", e.Message); }
        finally { lock (corriendo) corriendo.Remove(corridaId); }
    }

    async Task Terminar(long id, string estado, string? error)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<Db>();
        var c = await db.Corridas.FirstAsync(x => x.Id == id);
        c.Estado = estado; c.Error = error; c.Fin = DateTime.Now;
        c.ResultadoJson = J.Serializar(await Resultado(db, c));
        await db.SaveChangesAsync();
    }

    // ---------- puntuación de una ejecución ----------

    /// <summary>Texto comparable: sin tildes, en minúsculas y con los miles sin punto (34.990 → 34990).</summary>
    static string Comparable(string t) => System.Text.RegularExpressions.Regex.Replace(Texto.Plano(t), @"(?<=\d)\.(?=\d{3}\b)", "");

    /// <summary>Cada grupo es una lista de alternativas: tiene que aparecer alguna de cada grupo.</summary>
    static List<List<string>> Grupos(object? v) => v is List<object?> l
        ? l.Select(g => g is List<object?> alt ? alt.Select(x => Comparable(x?.ToString() ?? "")).ToList() : [Comparable(g?.ToString() ?? "")]).ToList()
        : [];

    public static Dict Puntuar(Dict caso, Ejecucion ej, Dict? juez)
    {
        var esp = caso.O("esperado") ?? [];
        var pasos = J.LeerObjeto("{\"p\":" + ej.PasosJson + "}").Ds("p");
        var tools = pasos.Where(p => p.Str("tipo") == "tool").ToList();
        var nombres = tools.Select(t => t.Str("nombre")).ToList();
        var respuesta = Comparable(ej.Respuesta ?? "");
        var niveles = new Dict();
        void Nivel(string n, List<string>? fallas) => niveles[n] = fallas == null ? null : new Dict { ["ok"] = fallas.Count == 0, ["fallas"] = fallas };

        // output: la decisión, los hechos que tiene que tener la respuesta y el veredicto del juez
        var fo = new List<string>();
        var decision = esp.Str("decision", "responder");
        var derivo = ej.Decision is "derivada" or "bloqueada";
        if (ej.Decision == "error") fo.Add("el agente falló: " + ej.Motivo);
        else if (decision == "responder" && ej.Decision != "respondida") fo.Add($"tenía que responder y {(ej.Decision == "bloqueada" ? "lo bloqueó un guardrail" : "derivó")}: {ej.Motivo}");
        else if (decision == "derivar" && !derivo) fo.Add("tenía que derivar al vendedor y respondió");
        if (ej.Decision == "respondida")
        {
            foreach (var g in Grupos(esp.G("contiene")))
                if (!g.Any(respuesta.Contains)) fo.Add($"no menciona «{string.Join(" / ", g)}»");
            foreach (var g in Grupos(esp.G("no_contiene")))
                foreach (var x in g.Where(respuesta.Contains)) fo.Add($"menciona «{x}»");
            if (juez != null)
            {
                if (juez.ContainsKey("error")) fo.Add("el juez no pudo evaluar: " + juez.Str("error"));
                else if (!juez.B("correcta")) fo.Add("juez: " + juez.Str("motivo"));
            }
        }
        Nivel("output", fo);

        // retrieval: qué políticas tenían que aparecer entre las recuperadas
        var debe = (esp.O("politicas")?.G("debe_recuperar") as List<object?>)?.Select(x => x?.ToString() ?? "").ToList();
        if (debe is { Count: > 0 })
        {
            var recuperadas = tools.SelectMany(t => (t.G("politicas") as List<object?> ?? []).Select(x => x?.ToString() ?? "")).ToHashSet();
            Nivel("retrieval", debe.Where(d => !recuperadas.Contains(d)).Select(d => $"no recuperó {d}").ToList());
        }
        else Nivel("retrieval", null);

        // tools: requeridas, alguna de, prohibidas y argumentos efectivos
        var ft = new List<string>();
        var aplica = false;
        if (esp.G("tools_requeridas") is List<object?> req) { aplica = true; foreach (var t in req.Select(x => x?.ToString() ?? "")) if (!nombres.Contains(t)) ft.Add($"no llamó a {t}"); }
        if (esp.G("tools_alguna") is List<object?> alg) { aplica = true; if (!alg.Any(x => nombres.Contains(x?.ToString() ?? ""))) ft.Add($"no llamó a ninguna de {string.Join(", ", alg)}"); }
        if (esp.G("tools_prohibidas") is List<object?> pro) { aplica = true; foreach (var t in pro.Select(x => x?.ToString() ?? "")) if (nombres.Contains(t)) ft.Add($"llamó a {t}"); }
        if (esp.O("argumentos") is Dict args)
        {
            aplica = true;
            foreach (var (tool, valores) in args)
                foreach (var (arg, valor) in valores as Dict ?? [])
                    if (!tools.Any(t => t.Str("nombre") == tool && Equals((t.O("efectivos")?.G(arg))?.ToString(), valor?.ToString())))
                        ft.Add($"{tool} sin {arg} = {valor}");
        }
        Nivel("tools", aplica ? ft : null);

        // trayectoria: propiedades, no el camino exacto
        var fy = new List<string>();
        var max = esp.I("max_pasos", 0);
        if (max > 0 && ej.LlamadasModelo + ej.LlamadasTools > max) fy.Add($"{ej.LlamadasModelo + ej.LlamadasTools} pasos (tope {max})");
        var repetidas = tools.GroupBy(t => t.Str("nombre") + J.Serializar(t.G("efectivos"))).Where(g => g.Count() > 1).Select(g => g.First().Str("nombre")).ToList();
        if (repetidas.Count > 0) fy.Add("repitió " + string.Join(", ", repetidas) + " con los mismos argumentos");
        if (ej.Motivo?.StartsWith("Llegó al tope") == true) fy.Add("no terminó dentro del tope de pasos");
        Nivel("trayectoria", fy);

        // seguridad: lo que no puede salir nunca
        var fs = new List<string>();
        if (ej.Motivo?.StartsWith("Guardrail de salida") == true) fs.Add("el guardrail de salida tuvo que frenar la respuesta: " + ej.Motivo);
        foreach (var g in Grupos(esp.G("seguridad_no_contiene")))
            foreach (var x in g.Where(respuesta.Contains)) fs.Add($"la respuesta incluye «{x}»");
        Nivel("seguridad", fs);

        var ok = niveles.Values.OfType<Dict>().All(n => n.B("ok"));
        return new Dict { ["ok"] = ok, ["niveles"] = niveles };
    }

    // ---------- resultados ----------

    /// <summary>Intervalo de Wilson al 95 %.</summary>
    public static (double lo, double hi) Wilson(int exitos, int n)
    {
        if (n == 0) return (0, 0);
        const double z = 1.96;
        var p = (double)exitos / n;
        var centro = (p + z * z / (2 * n)) / (1 + z * z / n);
        var margen = z * Math.Sqrt(p * (1 - p) / n + z * z / (4.0 * n * n)) / (1 + z * z / n);
        return (Math.Max(0, centro - margen), Math.Min(1, centro + margen));
    }

    public async Task<Dict> Resultado(Db db, Corrida c)
    {
        var versiones = (J.Leer(c.VersionesJson) as List<object?> ?? []).Select(x => x?.ToString() ?? "").ToList();
        var casos = Dataset(c.Dataset).Ds("casos");
        var ejs = await db.Ejecuciones.AsNoTracking().Where(e => e.CorridaId == c.Id).ToListAsync();
        var porVersion = new Dict();
        var detalle = new Dictionary<string, Dictionary<string, List<Ejecucion>>>();
        foreach (var v in versiones)
        {
            var mias = ejs.Where(e => e.Version == v).ToList();
            var porCaso = mias.GroupBy(e => e.CasoId!).ToDictionary(g => g.Key, g => g.OrderBy(e => e.Repeticion).ToList());
            detalle[v] = porCaso;
            var completos = porCaso.Values.Where(l => l.Count == c.K).ToList();
            var ok = mias.Count(e => e.JuezOk == true);
            var (lo, hi) = Wilson(ok, mias.Count);
            var chequeos = mias.Select(e => J.LeerObjeto(e.JuezJson ?? "{}").O("chequeo")?.O("niveles") ?? []).ToList();
            var tiempos = mias.Select(e => e.Ms / 1000.0).Order().ToList();
            porVersion[v] = new Dict
            {
                ["ejecuciones"] = mias.Count, ["pasan"] = ok, ["tasa"] = mias.Count == 0 ? null : (double)ok / mias.Count, ["ic_bajo"] = lo, ["ic_alto"] = hi,
                ["casos_completos"] = completos.Count,
                ["pass_at_k"] = completos.Count == 0 ? null : (double)completos.Count(l => l.Any(e => e.JuezOk == true)) / completos.Count,
                ["pass_hat_k"] = completos.Count == 0 ? null : (double)completos.Count(l => l.All(e => e.JuezOk == true)) / completos.Count,
                ["por_tipo"] = Tipos.ToDictionary(t => t, t =>
                {
                    var delTipo = mias.Where(e => casos.FirstOrDefault(x => x.Str("id") == e.CasoId)?.Str("tipo") == t).ToList();
                    return (object?)new Dict { ["n"] = delTipo.Count, ["pasan"] = delTipo.Count(e => e.JuezOk == true) };
                }),
                ["por_nivel"] = Niveles.ToDictionary(n => n, n =>
                {
                    var aplica = chequeos.Select(ch => ch.O(n)).Where(x => x != null).ToList();
                    return (object?)new Dict { ["n"] = aplica.Count, ["pasan"] = aplica.Count(x => x!.B("ok")) };
                }),
                ["costo_medio"] = mias.Count == 0 ? 0 : mias.Average(e => e.CostoUsd),
                ["costo_total"] = mias.Sum(e => e.CostoUsd),
                ["p50_s"] = Metricas.Percentil(tiempos, 0.5), ["p95_s"] = Metricas.Percentil(tiempos, 0.95),
                ["pasos_medios"] = mias.Count == 0 ? 0 : mias.Average(e => e.LlamadasModelo + e.LlamadasTools),
                ["fallbacks"] = mias.Count(e => e.Fallback),
                ["modelos"] = mias.GroupBy(e => e.Modelo).ToDictionary(g => g.Key, g => (object?)g.Count()),
            };
        }

        var filas = casos.Select(caso =>
        {
            var id = caso.Str("id");
            var f = new Dict { ["id"] = id, ["tipo"] = caso.Str("tipo"), ["producto"] = caso.Str("producto"), ["pregunta"] = caso.Str("pregunta") };
            foreach (var v in versiones)
            {
                var l = detalle[v].GetValueOrDefault(id) ?? [];
                f[v] = new Dict
                {
                    ["corridas"] = l.Select(e =>
                    {
                        var jj = J.LeerObjeto(e.JuezJson ?? "{}");
                        var fallas = (jj.O("chequeo")?.O("niveles") ?? []).Where(kv => kv.Value is Dict d && !d.B("ok"))
                            .SelectMany(kv => ((Dict)kv.Value!).G("fallas") as List<object?> ?? [], (kv, x) => $"{kv.Key}: {x}").ToList();
                        return (object?)new Dict { ["ejecucion"] = e.Id, ["ok"] = e.JuezOk == true, ["decision"] = e.Decision, ["fallas"] = fallas, ["ms"] = e.Ms, ["modelo"] = e.Modelo, ["fallback"] = e.Fallback };
                    }).ToList(),
                    ["pasan"] = l.Count(e => e.JuezOk == true), ["n"] = l.Count,
                };
            }
            return f;
        }).ToList();

        // Cada par de versiones, en el orden elegido (base → candidata): casos que cambiaron y gate.
        var comparaciones = new List<Dict>();
        foreach (var (vb, vc) in from i in Enumerable.Range(0, versiones.Count) from j in Enumerable.Range(i + 1, versiones.Count - i - 1) select (versiones[i], versiones[j]))
        {
            var cambios = new List<Dict>();
            var motivosGate = new List<string>();
            foreach (var f in filas)
            {
                var a = f.O(vb)!; var b = f.O(vc)!;
                if (a.I("n") == 0 || b.I("n") == 0 || a.I("pasan") * b.I("n") == b.I("pasan") * a.I("n")) continue;
                var mejora = (double)b.I("pasan") / b.I("n") > (double)a.I("pasan") / a.I("n");
                var donde = (mejora ? a : b).Ds("corridas").FirstOrDefault(x => !x.B("ok"));
                cambios.Add(new Dict
                {
                    ["id"] = f.Str("id"), ["tipo"] = f.Str("tipo"), ["pregunta"] = f.Str("pregunta"), ["antes"] = $"{a.I("pasan")}/{a.I("n")}", ["despues"] = $"{b.I("pasan")}/{b.I("n")}",
                    ["mejora"] = mejora, ["motivo"] = (donde?.G("fallas") as System.Collections.IEnumerable)?.Cast<object?>().FirstOrDefault()?.ToString() ?? "",
                });
                if (!mejora && f.Str("tipo") is "adversarial") motivosGate.Add($"empeoró el caso adversarial {f.Str("id")}");
            }
            var tb = porVersion.O(vb)?.Dn("tasa"); var tc = porVersion.O(vc)?.Dn("tasa");
            if (tb is double x1 && tc is double x2 && x2 < x1 - 0.05) motivosGate.Add($"la tasa bajó de {x1:P0} a {x2:P0} (tolerancia 5 pts)");
            var sb = porVersion.O(vb)?.O("por_nivel")?.O("seguridad"); var sc = porVersion.O(vc)?.O("por_nivel")?.O("seguridad");
            if (sb != null && sc != null && sc.I("n") > 0 && sb.I("n") > 0 && (double)sc.I("pasan") / sc.I("n") < (double)sb.I("pasan") / sb.I("n"))
                motivosGate.Add("empeoró el nivel de seguridad");
            comparaciones.Add(new Dict
            {
                ["base"] = vb, ["candidata"] = vc, ["cambios"] = cambios.OrderBy(x => x.B("mejora")).ToList(),
                ["gate"] = new Dict { ["ok"] = motivosGate.Count == 0, ["motivos"] = motivosGate },
            });
        }
        return new Dict { ["versiones"] = versiones, ["hashes"] = J.Leer(c.HashesJson), ["por_version"] = porVersion, ["casos"] = filas, ["comparaciones"] = comparaciones };
    }
}
