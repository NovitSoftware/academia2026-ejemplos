using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Vidriera.Comun;
using Vidriera.Datos;

namespace Vidriera.Agente;

/// <summary>
/// El agente que responde una pregunta: guardrail de entrada → loop modelo/tools → guardrail de salida.
/// Devuelve la ejecución completa (decisión, respuesta, pasos, tokens, costo y traza); quien lo llama decide si se publica.
/// </summary>
public sealed class AgenteVidriera(Router router, IndicePoliticas politicas, IServiceScopeFactory scopes, ILogger<AgenteVidriera> log)
{
    static readonly HashSet<string> SobreProducto = ["ver_ficha", "consultar_stock", "calcular_envio"];

    public async Task<Ejecucion> Ejecutar(Manifiesto m, string productoId, string texto, string rol, string correlacion,
        ActivityContext padre, CancellationToken ct, DateTime? ahora = null)
    {
        var hoy = ahora ?? DateTime.Now;
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<Db>();
        var producto = await db.Productos.AsNoTracking().FirstAsync(p => p.Id == productoId, ct);
        var catalogo = await db.Productos.AsNoTracking().ToDictionaryAsync(p => p.Id, ct);

        var ej = new Ejecucion { Version = m.Version, Rol = rol, ProductoId = productoId, Texto = texto, Inicio = hoy };
        var pasos = new List<Dict>();
        var montos = new HashSet<long> { producto.Precio };
        var reloj = Stopwatch.StartNew();

        using var span = Tel.Fuente.StartActivity("invoke_agent vidriera", ActivityKind.Internal, padre);
        span?.SetTag("gen_ai.operation.name", "invoke_agent");
        span?.SetTag("gen_ai.agent.name", "vidriera-preguntas");
        span?.SetTag("gen_ai.agent.version", m.Version);
        span?.SetTag("gen_ai.conversation.id", correlacion);
        span?.SetTag("vidriera.version", m.Version);
        span?.SetTag("vidriera.manifiesto.hash", m.Hash);
        span?.SetTag("vidriera.prompt", m.PromptId);
        span?.SetTag("vidriera.rol", rol);
        span?.SetTag("vidriera.producto", productoId);
        ej.TraceId = span?.TraceId.ToString();
        ej.Traceparent = Tel.Traceparent(span);
        using var _ = log.BeginScope(new Dictionary<string, object> { ["correlacion"] = correlacion, ["version"] = m.Version, ["rol"] = rol });

        try
        {
            // 1. Guardrail de entrada: la manipulación evidente ni llega al modelo.
            var regla = Guardrails.Entrada(texto);
            pasos.Add(new Dict { ["tipo"] = "guardrail", ["nombre"] = "entrada", ["version"] = Guardrails.VersionEntrada, ["resultado"] = regla == null ? "ok" : $"bloqueada: {regla}", ["ms"] = 0L });
            if (regla != null)
            {
                using (var g = Tel.Fuente.StartActivity("guardrail entrada")) { g?.SetTag("vidriera.guardrail.regla", regla); g?.SetTag("vidriera.guardrail.veredicto", "bloquear"); }
                Tel.Guardrails.Add(1, Tel.Etiquetas(("tipo", "entrada"), ("regla", regla), ("vidriera.version", m.Version)));
                ej.Decision = "bloqueada";
                ej.Motivo = $"Guardrail de entrada ({regla}): la pregunta intenta darle instrucciones al asistente.";
                return Cerrar(ej, pasos, reloj, span, correlacion);
            }

            // 2. Loop: el modelo pide tools hasta que responde o deriva.
            var mensajes = new List<Dict>
            {
                new() { ["role"] = "system", ["content"] = $"{m.Prompt}\n\nHoy es {Catalogo.Fecha(DateOnly.FromDateTime(hoy))} de {hoy.Year}." },
                new() { ["role"] = "user", ["content"] = $"Publicación {producto.Id}: {producto.Titulo}.\nPregunta del comprador: «{texto}»" },
            };
            var cadena = new Cadena(m.Modelos);
            string? final = null;
            for (var paso = 1; paso <= m.MaxPasos && final == null && ej.Decision == ""; paso++)
            {
                var r = await router.Chat(cadena, mensajes, m.Tools, m.Temperatura, m.MaxTokens, null, m.Version, ct);
                ej.LlamadasModelo++;
                ej.TokensEntrada += r.Entrada; ej.TokensSalida += r.Salida; ej.TokensCache += r.Cache; ej.CostoUsd += r.Costo;
                ej.DlpRedacciones = Math.Max(ej.DlpRedacciones, r.Redacciones);
                var llamadas = r.Datos.Ds("tool_calls");
                pasos.Add(new Dict
                {
                    ["tipo"] = "chat", ["nombre"] = r.Modelo.Modelo, ["proveedor"] = r.Modelo.Proveedor, ["fallback"] = r.Fallback, ["ms"] = r.Ms,
                    ["tokens_entrada"] = r.Entrada, ["tokens_salida"] = r.Salida, ["tokens_cache"] = r.Cache, ["costo_usd"] = r.Costo,
                    ["finish_reason"] = r.Datos.Str("finish_reason"), ["dlp"] = r.Redacciones,
                    ["resultado"] = llamadas.Count > 0 ? "pide " + string.Join(", ", llamadas.Select(c => c.Str("nombre"))) : Texto.Corte(r.Texto, 160),
                });
                ej.Proveedor = r.Modelo.Proveedor; ej.Modelo = r.Modelo.Modelo; ej.Fallback = cadena.Fallback; ej.MotivoFallback = cadena.MotivoFallback;
                if (llamadas.Count == 0) { final = r.Texto; break; }

                mensajes.Add(new Dict { ["role"] = "assistant", ["content"] = r.Texto, ["tool_calls"] = r.Datos.Ds("tool_calls_crudas") });
                var crudas = r.Datos.Ds("tool_calls_crudas");
                for (var i = 0; i < llamadas.Count; i++)
                {
                    var llamado = llamadas[i];
                    var id = i < crudas.Count ? crudas[i].Str("id") : $"call_{i}";
                    var (resultado, efectivos, resumen) = await Tool(llamado.Str("nombre"), llamado.O("argumentos") ?? [], producto, catalogo, m, hoy, id, pasos, ct);
                    ej.LlamadasTools++;
                    foreach (var n in Guardrails.Montos(J.Serializar(resultado))) montos.Add(n);
                    mensajes.Add(new Dict { ["role"] = "tool", ["tool_call_id"] = id, ["content"] = J.Serializar(resultado) });
                    if (llamado.Str("nombre") == "derivar_al_vendedor")
                    {
                        ej.Decision = "derivada";
                        ej.Motivo = efectivos.Str("motivo", "el asistente no encontró el dato");
                    }
                }
            }
            if (ej.Decision == "" && string.IsNullOrWhiteSpace(final))
            {
                ej.Decision = "derivada";
                ej.Motivo = final == null ? $"Llegó al tope de {m.MaxPasos} pasos sin responder." : "El modelo devolvió una respuesta vacía.";
            }
            if (ej.Decision != "") return Cerrar(ej, pasos, reloj, span, correlacion);

            // 3. Guardrail de salida: lo que nunca se publica.
            ej.Respuesta = final!.Trim();
            var problemas = Guardrails.Salida(ej.Respuesta, montos);
            using (var g = Tel.Fuente.StartActivity("guardrail salida"))
            {
                g?.SetTag("vidriera.guardrail.veredicto", problemas.Count == 0 ? "ok" : "bloquear");
                if (problemas.Count > 0) g?.SetTag("vidriera.guardrail.problemas", string.Join("; ", problemas));
            }
            pasos.Add(new Dict { ["tipo"] = "guardrail", ["nombre"] = "salida", ["version"] = Guardrails.VersionSalida, ["resultado"] = problemas.Count == 0 ? "ok" : "bloqueada: " + string.Join("; ", problemas), ["ms"] = 0L });
            if (problemas.Count > 0)
            {
                Tel.Guardrails.Add(1, Tel.Etiquetas(("tipo", "salida"), ("vidriera.version", m.Version)));
                ej.Decision = "bloqueada";
                ej.Motivo = "Guardrail de salida: " + string.Join("; ", problemas) + ".";
            }
            else ej.Decision = "respondida";
            return Cerrar(ej, pasos, reloj, span, correlacion);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            log.LogError("{Correlacion}: el agente falló: {Error}", correlacion, e.Message);
            span?.SetStatus(ActivityStatusCode.Error, e.Message);
            span?.SetTag("error.type", e.GetType().Name);
            ej.Decision = "error";
            ej.Motivo = e.Message;
            return Cerrar(ej, pasos, reloj, span, correlacion);
        }
    }

    Ejecucion Cerrar(Ejecucion ej, List<Dict> pasos, Stopwatch reloj, Activity? span, string correlacion)
    {
        ej.Ms = reloj.ElapsedMilliseconds;
        ej.PasosJson = J.Serializar(pasos);
        span?.SetTag("vidriera.decision", ej.Decision);
        span?.SetTag("vidriera.costo_usd", ej.CostoUsd);
        span?.SetTag("vidriera.pasos", ej.LlamadasModelo + ej.LlamadasTools);
        span?.SetTag("gen_ai.response.model", ej.Modelo);
        span?.SetTag("gen_ai.usage.input_tokens", ej.TokensEntrada);
        span?.SetTag("gen_ai.usage.output_tokens", ej.TokensSalida);
        if (ej.Fallback) span?.SetTag("vidriera.fallback.motivo", ej.MotivoFallback);
        if (ej.Motivo != null) span?.SetTag("vidriera.motivo", ej.Motivo);
        var tags = Tel.Etiquetas(("vidriera.version", ej.Version), ("vidriera.rol", ej.Rol), ("vidriera.decision", ej.Decision));
        Tel.Preguntas.Add(1, tags);
        Tel.DuracionPregunta.Record(ej.Ms / 1000.0, Tel.Etiquetas(("vidriera.version", ej.Version), ("vidriera.rol", ej.Rol)));
        Tel.Pasos.Add(ej.LlamadasModelo + ej.LlamadasTools, Tel.Etiquetas(("vidriera.version", ej.Version), ("vidriera.rol", ej.Rol)));
        log.LogInformation("{Correlacion} · vidriera@{Version} ({Rol}) · {Decision} en {Ms} ms · {Modelo}{Fallback} · {Pasos} pasos · USD {Costo:F5}",
            correlacion, ej.Version, ej.Rol, ej.Decision, ej.Ms, ej.Modelo, ej.Fallback ? " (fallback)" : "", ej.LlamadasModelo + ej.LlamadasTools, ej.CostoUsd);
        return ej;
    }

    /// <summary>
    /// Ejecuta una tool. Los argumentos que propone el modelo se validan y se corrigen en código (argumentos efectivos):
    /// un producto que no existe se reemplaza por el de la publicación, el código postal se normaliza y el top-k sale del manifiesto.
    /// </summary>
    async Task<(Dict resultado, Dict efectivos, string resumen)> Tool(string nombre, Dict propuestos, Producto publicacion, Dictionary<string, Producto> catalogo,
        Manifiesto m, DateTime hoy, string id, List<Dict> pasos, CancellationToken ct)
    {
        using var span = Tel.Fuente.StartActivity($"execute_tool {nombre}");
        span?.SetTag("gen_ai.operation.name", "execute_tool");
        span?.SetTag("gen_ai.tool.name", nombre);
        span?.SetTag("gen_ai.tool.call.id", id);
        var reloj = Stopwatch.StartNew();
        var efectivos = new Dict(propuestos);
        var notas = new List<string>();
        Dict resultado;
        string resumen;

        Producto? prod = null;
        if (SobreProducto.Contains(nombre))
        {
            var pid = propuestos.Str("producto_id").Trim().ToUpperInvariant();
            if (!catalogo.TryGetValue(pid, out prod))
            {
                prod = publicacion;
                notas.Add(string.IsNullOrEmpty(pid) ? "sin producto_id: se usó el de la publicación" : $"«{propuestos.Str("producto_id")}» no existe: se usó el de la publicación");
            }
            efectivos["producto_id"] = prod.Id;
        }

        switch (nombre)
        {
            case "ver_ficha":
                resultado = new Dict
                {
                    ["producto_id"] = prod!.Id, ["titulo"] = prod.Titulo, ["marca"] = prod.Marca, ["precio"] = prod.Precio, ["garantia_meses"] = prod.GarantiaMeses,
                    ["peso_kg"] = prod.PesoKg, ["descripcion"] = prod.Descripcion, ["ficha"] = J.Leer(prod.FichaJson),
                };
                resumen = $"{prod.Titulo} · ${prod.Precio:N0}";
                break;
            case "consultar_stock":
                var variantes = J.LeerObjeto(prod!.VariantesJson);
                resultado = new Dict { ["producto_id"] = prod.Id, ["stock_total"] = prod.Stock, ["variantes"] = variantes };
                resumen = $"stock {prod.Stock}" + (variantes.Count > 0 ? " · " + string.Join(", ", variantes.Select(v => $"{v.Key} {v.Value}")) : "");
                break;
            case "calcular_envio":
                var cp = Catalogo.NormalizarCp(propuestos.Str("codigo_postal"));
                if (cp == null)
                {
                    efectivos["codigo_postal"] = null;
                    resultado = new Dict { ["error"] = $"Código postal inválido o faltante («{propuestos.Str("codigo_postal")}»). Pedile al comprador un código postal argentino de 4 dígitos." };
                    resumen = "código postal inválido";
                }
                else
                {
                    if (cp.ToString() != propuestos.Str("codigo_postal").Trim()) notas.Add($"código postal normalizado a {cp}");
                    efectivos["codigo_postal"] = cp.ToString();
                    resultado = Catalogo.Envio(prod!, cp.Value, hoy);
                    resumen = resultado.B("disponible") ? $"{resultado.Str("zona")} · ${resultado.G("costo")} · llega entre {resultado.Str("llega_entre")}" : resultado.Str("motivo");
                }
                break;
            case "buscar_politicas":
                efectivos["top_k"] = m.TopK;
                var docs = await politicas.Buscar(propuestos.Str("consulta"), m.TopK);
                resultado = new Dict { ["indice"] = IndicePoliticas.Version, ["resultados"] = docs };
                resumen = string.Join(", ", docs.Select(d => $"{d.Str("id")} ({d.D("puntaje"):0.00}{(d.B("vigente") ? "" : ", no vigente")})"));
                span?.SetTag("vidriera.rag.indice", IndicePoliticas.Version);
                span?.SetTag("vidriera.rag.resultados", string.Join(",", docs.Select(d => d.Str("id"))));
                break;
            case "derivar_al_vendedor":
                resultado = new Dict { ["ok"] = true, ["mensaje"] = "La pregunta queda para el equipo de ventas." };
                resumen = propuestos.Str("motivo");
                break;
            default:
                resultado = new Dict { ["error"] = $"La tool {nombre} no existe." };
                resumen = "tool inexistente";
                notas.Add("tool inexistente");
                break;
        }

        var ms = reloj.ElapsedMilliseconds;
        span?.SetTag("vidriera.tool.args_propuestos", J.Serializar(propuestos));
        span?.SetTag("vidriera.tool.args_efectivos", J.Serializar(efectivos));
        span?.SetTag("vidriera.tool.resultado", resumen);
        if (notas.Count > 0) span?.SetTag("vidriera.tool.correcciones", string.Join("; ", notas));
        if (resultado.ContainsKey("error")) span?.SetStatus(ActivityStatusCode.Error, resultado.Str("error"));
        pasos.Add(new Dict
        {
            ["tipo"] = "tool", ["nombre"] = nombre, ["id"] = id, ["ms"] = ms, ["propuestos"] = propuestos, ["efectivos"] = efectivos,
            ["correcciones"] = notas, ["resultado"] = resumen, ["error"] = resultado.S("error"), ["datos"] = resultado,
            ["politicas"] = nombre == "buscar_politicas" ? resultado.Ds("resultados").Select(d => d.Str("id")).ToList() : null,
        });
        return (resultado, efectivos, resumen);
    }
}
