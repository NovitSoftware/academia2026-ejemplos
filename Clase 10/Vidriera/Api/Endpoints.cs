using Microsoft.EntityFrameworkCore;
using Vidriera.Agente;
using Vidriera.Comun;
using Vidriera.Datos;
using Vidriera.Servicios;

namespace Vidriera.Api;

public static class Endpoints
{
    static Dict ProductoDict(Producto p, bool completo = false)
    {
        var d = new Dict
        {
            ["id"] = p.Id, ["titulo"] = p.Titulo, ["categoria"] = p.Categoria, ["marca"] = p.Marca, ["precio"] = p.Precio, ["stock"] = p.Stock,
            ["envio_gratis"] = p.Precio >= 80000 && p.PesoKg <= 15, ["cuota"] = (long)Math.Round(p.Precio / 6.0),
        };
        if (completo)
        {
            d["descripcion"] = p.Descripcion; d["garantia_meses"] = p.GarantiaMeses; d["peso_kg"] = p.PesoKg;
            d["ficha"] = J.Leer(p.FichaJson); d["variantes"] = J.Leer(p.VariantesJson);
        }
        return d;
    }

    static Dict PreguntaDict(Pregunta p, Ejecucion? e = null, string? titulo = null) => new()
    {
        ["id"] = p.Id, ["codigo"] = p.Codigo, ["producto_id"] = p.ProductoId, ["producto"] = titulo, ["comprador"] = p.Comprador, ["texto"] = p.Texto,
        ["origen"] = p.Origen, ["creada"] = p.Creada, ["estado"] = p.Estado, ["respuesta"] = p.Respuesta, ["respondida"] = p.Respondida,
        ["respondida_por"] = p.RespondidaPor, ["version"] = p.Version, ["ejecucion_id"] = p.EjecucionId, ["motivo_derivacion"] = p.MotivoDerivacion,
        ["feedback"] = p.Feedback,
        ["agente"] = e == null ? null : new Dict
        {
            ["decision"] = e.Decision, ["modelo"] = e.Modelo, ["proveedor"] = e.Proveedor, ["fallback"] = e.Fallback, ["ms"] = e.Ms, ["costo_usd"] = e.CostoUsd,
            ["pasos"] = e.LlamadasModelo + e.LlamadasTools, ["juez"] = e.JuezOk, ["juez_estado"] = e.JuezEstado, ["trace_id"] = e.TraceId, ["respuesta_original"] = e.Respuesta,
        },
    };

    public static void Mapear(WebApplication app)
    {
        var grafana = (app.Configuration["Telemetria:Grafana"] ?? "http://localhost:3020").TrimEnd('/');
        string Traza(string? traceId) => traceId == null ? "" : grafana + "/explore?schemaVersion=1&panes=" + Uri.EscapeDataString(J.Serializar(new Dict
        {
            ["t"] = new Dict
            {
                ["datasource"] = "tempo",
                ["queries"] = new List<object?> { new Dict { ["refId"] = "A", ["datasource"] = new Dict { ["type"] = "tempo", ["uid"] = "tempo" }, ["queryType"] = "traceql", ["query"] = traceId } },
                ["range"] = new Dict { ["from"] = "now-24h", ["to"] = "now" },
            },
        }));

        app.MapGet("/api/config", () => Http.Json(new Dict { ["grafana"] = grafana, ["tablero_grafana"] = grafana + "/d/vidriera/vidriera" }));

        // ---------- tienda ----------
        app.MapGet("/api/tienda/productos", async (Db db) =>
        {
            var ps = await db.Productos.AsNoTracking().OrderBy(p => p.Id).ToListAsync();
            var preguntas = await db.Preguntas.AsNoTracking().Where(p => p.Estado == "respondida").GroupBy(p => p.ProductoId).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N);
            return Http.Json(ps.Select(p => ProductoDict(p).Con(new Dict { ["preguntas"] = preguntas.GetValueOrDefault(p.Id) })).ToList());
        });

        app.MapGet("/api/tienda/productos/{id}", async (string id, Db db) =>
        {
            var p = await db.Productos.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id) ?? throw new ErrorHttp(404, "No existe la publicación.");
            var preguntas = await db.Preguntas.AsNoTracking().Where(x => x.ProductoId == id && x.Estado != "borrada").OrderByDescending(x => x.Id).Take(40).ToListAsync();
            return Http.Json(ProductoDict(p, true).Con(new Dict
            {
                ["preguntas"] = preguntas.Select(q => new Dict
                {
                    ["id"] = q.Id, ["codigo"] = q.Codigo, ["comprador"] = q.Comprador, ["texto"] = q.Texto, ["creada"] = q.Creada,
                    // Al comprador no se le muestra el motivo interno: solo si hay respuesta o si la va a contestar una persona.
                    ["estado"] = q.Estado is "pendiente" or "procesando" ? "esperando" : q.Estado, ["respuesta"] = q.Respuesta, ["respondida"] = q.Respondida, ["respondida_por"] = q.RespondidaPor,
                }).ToList(),
            }));
        });

        app.MapPost("/api/tienda/productos/{id}/preguntas", async (string id, HttpRequest r, Db db, Timbre timbre) =>
        {
            var b = await Http.Cuerpo(r);
            var p = await Tienda.CrearPregunta(db, timbre, id, b.Str("comprador"), b.Str("texto"), "web");
            return Http.Json(new Dict { ["id"] = p.Id, ["codigo"] = p.Codigo });
        });

        // ---------- vendedor ----------
        app.MapGet("/api/vendedor/preguntas", async (string? filtro, Db db) =>
        {
            var q = db.Preguntas.AsNoTracking().AsQueryable();
            q = filtro switch
            {
                "derivadas" => q.Where(p => p.Estado == "derivada"),
                "asistente" => q.Where(p => p.RespondidaPor == "asistente" && p.Estado == "respondida"),
                "pendientes" => q.Where(p => p.Estado == "pendiente" || p.Estado == "procesando"),
                _ => q,
            };
            var l = await q.OrderByDescending(p => p.Id).Take(60).ToListAsync();
            var ids = l.Where(p => p.EjecucionId != null).Select(p => p.EjecucionId!.Value).ToList();
            var ejs = await db.Ejecuciones.AsNoTracking().Where(e => ids.Contains(e.Id)).ToDictionaryAsync(e => e.Id);
            var titulos = await db.Productos.AsNoTracking().ToDictionaryAsync(p => p.Id, p => p.Titulo);
            var conteo = await db.Preguntas.AsNoTracking().GroupBy(p => p.Estado).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N);
            return Http.Json(new Dict
            {
                ["preguntas"] = l.Select(p => PreguntaDict(p, p.EjecucionId is long e ? ejs.GetValueOrDefault(e) : null, titulos.GetValueOrDefault(p.ProductoId))).ToList(),
                ["conteo"] = conteo.ToDictionary(k => k.Key, k => (object?)k.Value),
            });
        });

        app.MapPost("/api/vendedor/preguntas/{id:long}/{accion}", async (long id, string accion, HttpRequest r, Db db) =>
        {
            var b = await Http.Cuerpo(r);
            var p = await db.Preguntas.FirstOrDefaultAsync(x => x.Id == id) ?? throw new ErrorHttp(404, "No existe la pregunta.");
            var porAsistente = p.RespondidaPor == "asistente";
            switch (accion)
            {
                case "aceptar":
                    if (!porAsistente) throw new ErrorHttp(400, "Solo se aceptan respuestas del asistente.");
                    p.Feedback = "aceptada";
                    break;
                case "editar":
                case "responder":
                    var texto = b.Str("texto").Trim();
                    if (texto.Length < 2) throw new ErrorHttp(400, "Escribí la respuesta.");
                    if (accion == "editar" && porAsistente) p.Feedback = "editada";
                    p.Respuesta = texto; p.Estado = "respondida"; p.Respondida ??= DateTime.Now;
                    if (accion == "responder") { p.RespondidaPor = "vendedor"; p.Respondida = DateTime.Now; }
                    break;
                case "borrar":
                    if (porAsistente) p.Feedback = "borrada";
                    p.Estado = "borrada";
                    break;
                default: throw new ErrorHttp(400, "Acción desconocida.");
            }
            if (p.Feedback != null && accion != "responder") p.FeedbackEn = DateTime.Now;
            string? traza = null;
            if (p.EjecucionId != null && porAsistente && accion != "responder")
            {
                var e = await db.Ejecuciones.AsNoTracking().FirstOrDefaultAsync(x => x.Id == p.EjecucionId);
                traza = e?.TraceId;
                if (e != null) Tel.Feedback.Add(1, Tel.Etiquetas(("vidriera.version", e.Version), ("tipo", p.Feedback)));
            }
            db.Auditoria.Add(new Auditoria { Actor = "vendedor", Accion = accion + "_respuesta", Objeto = p.Codigo, Detalle = Texto.Corte(p.Respuesta ?? "", 200), TraceId = traza });
            await db.SaveChangesAsync();
            return Http.Json(new Dict { ["ok"] = true });
        });

        // ---------- detalle de una ejecución (trayectoria) ----------
        app.MapGet("/api/ejecuciones/{id:long}", async (long id, Db db) =>
        {
            var e = await db.Ejecuciones.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id) ?? throw new ErrorHttp(404, "No existe la ejecución.");
            var p = e.PreguntaId == null ? null : await db.Preguntas.AsNoTracking().FirstOrDefaultAsync(x => x.Id == e.PreguntaId);
            var sombra = e.PreguntaId == null ? [] : await db.Ejecuciones.AsNoTracking().Where(x => x.PreguntaId == e.PreguntaId && x.Id != e.Id).Select(x => x.Id).ToListAsync();
            var pasos = J.LeerObjeto("{\"p\":" + e.PasosJson + "}").Ds("p");
            return Http.Json(new Dict
            {
                ["id"] = e.Id, ["version"] = e.Version, ["rol"] = e.Rol, ["producto_id"] = e.ProductoId, ["texto"] = e.Texto, ["decision"] = e.Decision,
                ["respuesta"] = e.Respuesta, ["motivo"] = e.Motivo, ["modelo"] = e.Modelo, ["proveedor"] = e.Proveedor, ["fallback"] = e.Fallback, ["motivo_fallback"] = e.MotivoFallback,
                ["tokens_entrada"] = e.TokensEntrada, ["tokens_salida"] = e.TokensSalida, ["tokens_cache"] = e.TokensCache, ["costo_usd"] = e.CostoUsd, ["ms"] = e.Ms,
                ["llamadas_modelo"] = e.LlamadasModelo, ["llamadas_tools"] = e.LlamadasTools, ["dlp"] = e.DlpRedacciones, ["inicio"] = e.Inicio,
                ["pasos"] = pasos, ["trace_id"] = e.TraceId, ["traza_url"] = Traza(e.TraceId), ["caso_id"] = e.CasoId, ["corrida_id"] = e.CorridaId, ["repeticion"] = e.Repeticion,
                ["juez_estado"] = e.JuezEstado, ["juez"] = e.JuezJson == null ? null : J.Leer(e.JuezJson), ["juez_ok"] = e.JuezOk,
                ["pregunta"] = p == null ? null : PreguntaDict(p), ["otras"] = sombra,
            });
        });

        app.MapPost("/api/ejecuciones/{id:long}/caso", async (long id, HttpRequest r, Db db, Evaluaciones ev) =>
        {
            var b = await Http.Cuerpo(r);
            var e = await db.Ejecuciones.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id) ?? throw new ErrorHttp(404, "No existe la ejecución.");
            var p = e.PreguntaId == null ? null : await db.Preguntas.AsNoTracking().FirstOrDefaultAsync(x => x.Id == e.PreguntaId);
            var rubrica = b.Str("rubrica").Trim();
            var decision = b.Str("decision", "responder");
            if (decision != "derivar" && rubrica.Length < 5) throw new ErrorHttp(400, "Escribí la rúbrica: qué tiene que decir una buena respuesta.");
            var slug = new string(Texto.Plano(e.Texto).Where(c => char.IsLetterOrDigit(c) || c == ' ').ToArray()).Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(3);
            var caso = new Dict
            {
                ["id"] = $"reg-{string.Join("-", slug)}-{(p?.Codigo ?? "E" + e.Id).ToLowerInvariant()}", ["tipo"] = "regresion", ["producto"] = e.ProductoId, ["pregunta"] = e.Texto,
                ["esperado"] = new Dict { ["decision"] = decision, ["max_pasos"] = 5L, ["rubrica"] = rubrica.Length > 0 ? rubrica : null },
                ["origen"] = $"{p?.Codigo ?? "ejecución " + e.Id}: vidriera@{e.Version} {(p?.Feedback is { } f ? $"(el vendedor la marcó como {f})" : "")}".Trim(),
            };
            var dataset = ev.AgregarCaso(caso);
            db.Auditoria.Add(new Auditoria { Actor = "vendedor", Accion = "agregar_caso_regresion", Objeto = dataset, Detalle = $"{caso.Str("id")}: {e.Texto}", TraceId = e.TraceId });
            await db.SaveChangesAsync();
            return Http.Json(new Dict { ["dataset"] = dataset, ["caso"] = caso.Str("id") });
        });

        // ---------- operación ----------
        app.MapGet("/api/operacion/tablero", async (int? minutos, Db db, Despliegues dep, Trafico tr, Repositorio repo) =>
        {
            var desde = DateTime.Now.AddMinutes(-(minutos ?? 60));
            var e = dep.Estado;
            var versiones = await db.Ejecuciones.AsNoTracking().Where(x => x.Rol == "produccion" && x.Inicio >= desde).Select(x => x.Version).Distinct().ToListAsync();
            foreach (var v in new[] { e.Estable, e.Candidata }) if (v != null && !versiones.Contains(v)) versiones.Add(v);
            var porVersion = new List<Dict>();
            foreach (var v in versiones.Order()) porVersion.Add((await Metricas.De(db, v, desde)).Con(new Dict { ["rol"] = v == e.Estable ? "estable" : v == e.Candidata ? e.Modo : "anterior" }));
            var todas = await db.Ejecuciones.AsNoTracking().Where(x => x.Rol == "produccion" && x.Inicio >= desde).Select(x => new { x.Inicio, x.Version, x.Ms, x.Decision, x.JuezOk }).ToListAsync();
            // Serie por minuto para el gráfico del tablero.
            var serie = todas.GroupBy(x => new DateTime(x.Inicio.Year, x.Inicio.Month, x.Inicio.Day, x.Inicio.Hour, x.Inicio.Minute, 0))
                .OrderBy(g => g.Key).Select(g => (object?)new Dict
                {
                    ["t"] = g.Key, ["n"] = g.Count(), ["por_version"] = g.GroupBy(x => x.Version).ToDictionary(v => v.Key, v => (object?)v.Count()),
                }).ToList();
            return Http.Json(new Dict
            {
                ["desde"] = desde, ["por_version"] = porVersion, ["serie"] = serie,
                ["despliegue"] = Despliegues.Publico(e),
                ["cola"] = await db.Preguntas.CountAsync(p => p.Estado == "pendiente" || p.Estado == "procesando"),
                ["juez_pendientes"] = await db.Ejecuciones.CountAsync(x => x.JuezEstado == "pendiente" && x.Rol != "evaluacion"),
                ["derivadas_sin_responder"] = await db.Preguntas.CountAsync(p => p.Estado == "derivada"),
                ["trafico"] = new Dict { ["activo"] = tr.Activo, ["intervalo_s"] = tr.IntervaloS, ["enviadas"] = tr.Enviadas },
            });
        });

        app.MapPost("/api/operacion/trafico", async (HttpRequest r, Db db, Trafico tr) =>
        {
            var b = await Http.Cuerpo(r);
            if (b.ContainsKey("activo")) tr.Activo = b.B("activo");
            if (b.ContainsKey("intervalo_s")) tr.IntervaloS = Math.Clamp(b.I("intervalo_s"), 2, 120);
            await tr.Guardar(db);
            return Http.Json(new Dict { ["activo"] = tr.Activo, ["intervalo_s"] = tr.IntervaloS });
        });

        app.MapGet("/api/operacion/versiones", async (Db db, Despliegues dep, Repositorio repo) =>
        {
            var e = dep.Estado;
            var ultimas = await db.Corridas.AsNoTracking().Where(c => c.Estado == "terminada").OrderByDescending(c => c.Id).Take(20).ToListAsync();
            Dict? UltimaEval(string v)
            {
                foreach (var c in ultimas)
                {
                    var r = J.LeerObjeto(c.ResultadoJson ?? "{}");
                    if (r.O("por_version")?.O(v) is Dict d && d.I("ejecuciones") > 0)
                        return new Dict { ["corrida"] = c.Id, ["dataset"] = c.Dataset, ["k"] = c.K, ["tasa"] = d.G("tasa"), ["ic_bajo"] = d.G("ic_bajo"), ["ic_alto"] = d.G("ic_alto"), ["pass_hat_k"] = d.G("pass_hat_k"), ["fecha"] = c.Fin };
                }
                return null;
            }
            Dict? gate = null;
            if (e.Candidata != null)
                foreach (var c in ultimas)
                {
                    var comp = J.LeerObjeto(c.ResultadoJson ?? "{}").Ds("comparaciones").FirstOrDefault(x => x.Str("base") == e.Estable && x.Str("candidata") == e.Candidata);
                    if (comp != null) { gate = comp.O("gate")!.Con(new Dict { ["corrida"] = c.Id }); break; }
                }
            var desde = e.Desde ?? DateTime.Now.AddHours(-1);
            var comparacion = e.Candidata == null ? null : new Dict
            {
                ["estable"] = await Metricas.De(db, e.Estable, desde),
                ["candidata"] = await Metricas.De(db, e.Candidata, desde, e.Modo == "sombra" ? "sombra" : "produccion"),
            };
            var sombra = new List<Dict>();
            if (e.Candidata != null && e.Modo == "sombra")
            {
                var ss = await db.Ejecuciones.AsNoTracking().Where(x => x.Rol == "sombra" && x.Version == e.Candidata && x.Inicio >= desde).OrderByDescending(x => x.Id).Take(12).ToListAsync();
                var pids = ss.Select(x => x.PreguntaId).ToList();
                var prod = await db.Ejecuciones.AsNoTracking().Where(x => x.Rol == "produccion" && pids.Contains(x.PreguntaId)).ToDictionaryAsync(x => x.PreguntaId!.Value);
                foreach (var s in ss)
                {
                    var pr = prod.GetValueOrDefault(s.PreguntaId!.Value);
                    sombra.Add(new Dict
                    {
                        ["pregunta_id"] = s.PreguntaId, ["codigo"] = $"P-{s.PreguntaId:0000}", ["texto"] = s.Texto, ["producto_id"] = s.ProductoId,
                        ["estable"] = pr == null ? null : new Dict { ["id"] = pr.Id, ["decision"] = pr.Decision, ["respuesta"] = pr.Respuesta ?? pr.Motivo, ["juez"] = pr.JuezOk, ["ms"] = pr.Ms, ["costo_usd"] = pr.CostoUsd, ["modelo"] = pr.Modelo },
                        ["candidata"] = new Dict { ["id"] = s.Id, ["decision"] = s.Decision, ["respuesta"] = s.Respuesta ?? s.Motivo, ["juez"] = s.JuezOk, ["ms"] = s.Ms, ["costo_usd"] = s.CostoUsd, ["modelo"] = s.Modelo },
                    });
                }
            }
            var historial = await db.Despliegues.AsNoTracking().OrderByDescending(x => x.Id).Take(20).ToListAsync();
            return Http.Json(new Dict
            {
                ["manifiestos"] = repo.Manifiestos.Values.OrderBy(m => m.Version).Select(m => m.Publico().Con(new Dict { ["ultima_eval"] = UltimaEval(m.Version) })).ToList(),
                ["despliegue"] = Despliegues.Publico(e), ["gate"] = gate, ["comparacion"] = comparacion, ["sombra"] = sombra,
                ["historial"] = historial.Select(h => new Dict
                {
                    ["cuando"] = h.Cuando, ["tipo"] = h.Tipo, ["estable"] = h.Estable, ["candidata"] = h.Candidata, ["porcentaje"] = h.Porcentaje, ["motivo"] = h.Motivo, ["actor"] = h.Actor,
                    ["metricas"] = h.MetricasJson == null ? null : J.Leer(h.MetricasJson),
                }).ToList(),
            });
        });

        app.MapGet("/api/operacion/manifiestos/{version}", (string version, Repositorio repo) => Http.Json(repo.Manifiesto(version).Publico(true)));

        app.MapPost("/api/operacion/despliegue", async (HttpRequest r, Db db, Despliegues dep) =>
        {
            var b = await Http.Cuerpo(r);
            var e = await dep.Aplicar(db, b, "operador");
            return Http.Json(Despliegues.Publico(e));
        });

        // ---------- evaluación ----------
        app.MapGet("/api/evaluacion/datasets", (Evaluaciones ev) => Http.Json(ev.Datasets()));
        app.MapGet("/api/evaluacion/datasets/{id}", (string id, Evaluaciones ev) => Http.Json(ev.Dataset(id)));

        app.MapGet("/api/evaluacion/corridas", async (Db db) =>
        {
            var l = await db.Corridas.AsNoTracking().OrderByDescending(c => c.Id).Take(20).ToListAsync();
            return Http.Json(l.Select(c =>
            {
                var r = J.LeerObjeto(c.ResultadoJson ?? "{}");
                return new Dict
                {
                    ["id"] = c.Id, ["inicio"] = c.Inicio, ["fin"] = c.Fin, ["dataset"] = c.Dataset, ["versiones"] = J.Leer(c.VersionesJson), ["k"] = c.K, ["estado"] = c.Estado,
                    ["total"] = c.Total, ["hechas"] = c.Hechas, ["error"] = c.Error,
                    ["resumen"] = r.O("por_version")?.ToDictionary(kv => kv.Key, kv => (object?)new Dict { ["tasa"] = (kv.Value as Dict)?.G("tasa"), ["pass_hat_k"] = (kv.Value as Dict)?.G("pass_hat_k") }),
                    ["gates"] = r.Ds("comparaciones").Select(x => new Dict { ["base"] = x.G("base"), ["candidata"] = x.G("candidata"), ["ok"] = x.O("gate")?.B("ok") }).ToList(),
                };
            }).ToList());
        });

        app.MapGet("/api/evaluacion/corridas/{id:long}", async (long id, Db db, Evaluaciones ev) =>
        {
            var c = await db.Corridas.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id) ?? throw new ErrorHttp(404, "No existe la corrida.");
            // Se calcula siempre desde las ejecuciones guardadas (mientras corre, con lo que ya terminó).
            var r = await ev.Resultado(db, c);
            return Http.Json(r.Con(new Dict
            {
                ["id"] = c.Id, ["inicio"] = c.Inicio, ["fin"] = c.Fin, ["dataset"] = c.Dataset, ["k"] = c.K, ["estado"] = c.Estado, ["total"] = c.Total,
                ["hechas"] = c.Hechas, ["juez"] = c.Juez, ["error"] = c.Error,
            }));
        });

        app.MapPost("/api/evaluacion/corridas", async (HttpRequest r, Db db, Evaluaciones ev) =>
        {
            var b = await Http.Cuerpo(r);
            var versiones = (b.G("versiones") as List<object?> ?? []).Select(x => x?.ToString() ?? "").ToList();
            var c = await ev.Lanzar(db, b.Str("dataset", ev.Datasets().First().Str("id")), versiones, b.I("k", 1));
            return Http.Json(new Dict { ["id"] = c.Id });
        });

        app.MapPost("/api/evaluacion/corridas/{id:long}/cancelar", (long id, Evaluaciones ev) => { ev.Cancelar(id); return Http.Json(new Dict { ["ok"] = true }); });

        // ---------- proveedores y auditoría ----------
        app.MapGet("/api/proveedores", async (Router router, Juez juez, IndicePoliticas indice, Repositorio repo) =>
        {
            var locales = await Cliente.Instancia.ModelosLocales();
            var necesarios = repo.Manifiestos.Values.SelectMany(m => m.Modelos).Concat(juez.Modelos).Where(m => m.Local).Select(m => m.Modelo)
                .Append(IndicePoliticas.ModeloEmbeddings).Distinct().ToList();
            return Http.Json(new Dict
            {
                ["proveedores"] = Cliente.Instancia.Proveedores.Values.Select(p => p.Publico()).ToList(),
                ["nvidia_activo"] = router.NvidiaActivo,
                ["breakers"] = router.Breakers.Select(b => new Dict { ["modelo"] = b.Key, ["estado"] = b.Value.Estado, ["fallas"] = b.Value.Fallas, ["hasta"] = b.Value.Hasta }).ToList(),
                ["cuotas"] = router.Cuotas.Select(c => new Dict { ["uso"] = c.Key, ["por_minuto"] = c.Value.limite, ["disponibles"] = c.Value.limitador.GetStatistics()?.CurrentAvailablePermits, ["en_espera"] = c.Value.limitador.GetStatistics()?.CurrentQueuedCount }).ToList(),
                ["ollama"] = locales == null ? null : new Dict
                {
                    ["modelos"] = locales,
                    ["necesarios"] = necesarios.Select(n => new Dict { ["modelo"] = n, ["instalado"] = locales.Any(l => l == n || l == n + ":latest") }).ToList(),
                },
                ["indice"] = new Dict { ["version"] = IndicePoliticas.Version, ["embeddings"] = IndicePoliticas.ModeloEmbeddings, ["modo"] = indice.Modo },
                ["juez"] = new Dict { ["prompt"] = repo.PromptJuezId, ["modelos"] = juez.Modelos.Select(m => m.Publico()).ToList() },
                ["precios"] = repo.PreciosVersion,
            });
        });

        app.MapPost("/api/proveedores/nvidia", async (HttpRequest r, Router router, Db db) =>
        {
            var b = await Http.Cuerpo(r);
            if (b.ContainsKey("activo"))
            {
                router.NvidiaActivo = b.B("activo");
                await db.Ajustar("nvidia_activo", router.NvidiaActivo ? "true" : "false");
                db.Auditoria.Add(new Auditoria { Actor = "operador", Accion = router.NvidiaActivo ? "activar_nvidia" : "desactivar_nvidia", Objeto = "proveedor nvidia", Detalle = "Interruptor de Operación → Proveedores" });
            }
            if (b.B("reiniciar_breaker")) foreach (var br in router.Breakers.Values) br.Reiniciar();
            await db.SaveChangesAsync();
            return Http.Json(new Dict { ["nvidia_activo"] = router.NvidiaActivo });
        });

        app.MapGet("/api/auditoria", async (Db db) =>
        {
            var l = await db.Auditoria.AsNoTracking().OrderByDescending(a => a.Id).Take(150).ToListAsync();
            return Http.Json(l.Select(a => new Dict
            {
                ["id"] = a.Id, ["cuando"] = a.Cuando, ["actor"] = a.Actor, ["accion"] = a.Accion, ["objeto"] = a.Objeto, ["detalle"] = a.Detalle,
                ["trace_id"] = a.TraceId, ["traza_url"] = a.TraceId == null ? null : Traza(a.TraceId),
            }).ToList());
        });
    }
}
