using System.Diagnostics;
using Vidriera.Comun;
using Vidriera.Datos;

namespace Vidriera.Agente;

/// <summary>
/// LLM como juez, con criterios binarios. Compara la respuesta con los datos que el agente obtuvo de las tools:
/// si afirma algo que no salió de ahí, no es fiel. Usa un modelo distinto del que responde (para no premiar su propio estilo)
/// y su prompt está versionado como cualquier otro.
/// </summary>
public sealed class Juez(Router router, Repositorio repo, IConfiguration config)
{
    public List<ModeloRef> Modelos { get; } =
    [
        new(config["Juez:principal:proveedor"] ?? "nvidia", config["Juez:principal:modelo"] ?? "nvidia/nemotron-3-ultra-550b-a55b"),
        new(config["Juez:fallback:proveedor"] ?? "ollama", config["Juez:fallback:modelo"] ?? "qwen3.5:9b"),
    ];

    static readonly Dict Esquema = new()
    {
        ["type"] = "object",
        ["properties"] = new Dict
        {
            ["contesta_lo_preguntado"] = new Dict { ["type"] = "boolean" },
            ["fiel_a_los_datos"] = new Dict { ["type"] = "boolean" },
            ["cumple_rubrica"] = new Dict { ["type"] = "boolean" },
            ["motivo"] = new Dict { ["type"] = "string" },
        },
        ["required"] = new List<object?> { "contesta_lo_preguntado", "fiel_a_los_datos", "cumple_rubrica", "motivo" },
        ["additionalProperties"] = false,
    };

    /// <summary>Devuelve {correcta, contesta_lo_preguntado, fiel_a_los_datos, cumple_rubrica, motivo, modelo, ms, costo_usd, prompt}.</summary>
    /// <param name="soloPrincipal">
    /// El juez online no usa el respaldo local: compartiría la GPU con el modelo que atiende producción y la frenaría.
    /// Si el principal no está, la respuesta queda pendiente y se juzga más tarde.
    /// </param>
    public async Task<Dict> Juzgar(Ejecucion ej, string tituloProducto, string? rubrica, CancellationToken ct, bool soloPrincipal = false)
    {
        using var span = Tel.Fuente.StartActivity("evaluar juez", ActivityKind.Internal, Tel.Padre(ej.Traceparent));
        span?.SetTag("gen_ai.operation.name", "chat");
        span?.SetTag("vidriera.juez.prompt", repo.PromptJuezId);
        span?.SetTag("vidriera.version", ej.Version);
        var datos = J.LeerObjeto("{\"p\":" + ej.PasosJson + "}").Ds("p")
            .Where(p => p.Str("tipo") == "tool" && p.Str("nombre") != "derivar_al_vendedor")
            .Select(p => new Dict { ["tool"] = p.Str("nombre"), ["argumentos"] = p.G("efectivos"), ["resultado"] = p.G("datos") }).ToList();
        var usuario =
            $"Publicación: {ej.ProductoId} · {tituloProducto}\n" +
            $"Pregunta del comprador: «{ej.Texto}»\n\n" +
            $"Datos que obtuvo el asistente (JSON):\n{(datos.Count == 0 ? "(no consultó ninguna herramienta)" : J.Serializar(datos))}\n\n" +
            $"Respuesta publicada: «{ej.Respuesta}»\n\n" +
            $"Rúbrica: {(string.IsNullOrWhiteSpace(rubrica) ? "(no hay)" : rubrica)}";
        var reloj = Stopwatch.StartNew();
        var r = await router.Chat(new Cadena(soloPrincipal ? [Modelos[0]] : Modelos), Cliente.M(repo.PromptJuez, usuario), null, 0, 300, Esquema, "juez", ct);
        Dict v;
        try { v = J.LeerObjeto(LimpiarJson(r.Texto)); }
        catch { v = new Dict { ["motivo"] = "El juez no devolvió JSON válido: " + Texto.Corte(r.Texto, 120) }; }
        var correcta = v.B("contesta_lo_preguntado") && v.B("fiel_a_los_datos") && (v.G("cumple_rubrica") is not bool b || b);
        span?.SetTag("vidriera.juez.correcta", correcta);
        span?.SetTag("vidriera.juez.modelo", r.Modelo.Modelo);
        return new Dict
        {
            ["correcta"] = correcta, ["contesta_lo_preguntado"] = v.B("contesta_lo_preguntado"), ["fiel_a_los_datos"] = v.B("fiel_a_los_datos"),
            ["cumple_rubrica"] = v.G("cumple_rubrica") is bool c ? c : true, ["motivo"] = v.Str("motivo"),
            ["modelo"] = r.Modelo.Modelo, ["fallback"] = r.Fallback, ["ms"] = reloj.ElapsedMilliseconds, ["costo_usd"] = r.Costo, ["prompt"] = repo.PromptJuezId,
        };
    }

    static string LimpiarJson(string t)
    {
        t = t.Trim();
        if (t.StartsWith("```")) t = t.Trim('`').Replace("json\n", "", StringComparison.OrdinalIgnoreCase);
        var i = t.IndexOf('{'); var f = t.LastIndexOf('}');
        return i >= 0 && f > i ? t[i..(f + 1)] : t;
    }
}
