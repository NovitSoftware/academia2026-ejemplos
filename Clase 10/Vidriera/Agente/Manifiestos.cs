using System.Security.Cryptography;
using System.Text;
using Vidriera.Comun;
using YamlDotNet.Serialization;

namespace Vidriera.Agente;

public sealed record ModeloRef(string Proveedor, string Modelo)
{
    public bool Local => Proveedor == "ollama";
    public override string ToString() => $"{Proveedor}/{Modelo}";
    public Dict Publico() => new() { ["proveedor"] = Proveedor, ["modelo"] = Modelo, ["local"] = Local };
}

/// <summary>Una versión del agente, leída de manifiestos/vidriera-X.Y.Z.yaml con los prompts y tools a los que apunta.</summary>
public sealed class Manifiesto
{
    public required string Version { get; init; }
    public required string Agente { get; init; }
    public required string Descripcion { get; init; }
    public required string Fecha { get; init; }
    public required string Yaml { get; init; }
    public required string Hash { get; init; }
    public required List<ModeloRef> Modelos { get; init; }  // principal y fallbacks, en orden
    public required string PromptId { get; init; }
    public required string Prompt { get; init; }
    public required string ToolsId { get; init; }
    public required List<Dict> Tools { get; init; }
    public double Temperatura { get; init; }
    public int MaxPasos { get; init; }
    public int MaxTokens { get; init; }
    public int TopK { get; init; }
    public string Indice { get; init; } = "";
    public string Embeddings { get; init; } = "";
    public string Precios { get; init; } = "";
    public Dict Guardrails { get; init; } = [];
    public ModeloRef Principal => Modelos[0];

    public Dict Publico(bool completo = false)
    {
        var d = new Dict
        {
            ["version"] = Version, ["agente"] = Agente, ["descripcion"] = Descripcion, ["fecha"] = Fecha, ["hash"] = Hash,
            ["principal"] = Principal.Publico(), ["fallback"] = Modelos.Skip(1).Select(m => m.Publico()).ToList(),
            ["prompt"] = PromptId, ["tools"] = ToolsId, ["temperatura"] = Temperatura, ["max_pasos"] = MaxPasos, ["top_k"] = TopK,
            ["indice"] = Indice, ["embeddings"] = Embeddings, ["precios"] = Precios, ["guardrails"] = Guardrails,
        };
        if (completo) { d["yaml"] = Yaml; d["texto_prompt"] = Prompt; }
        return d;
    }
}

/// <summary>Todo lo versionado que cambia el comportamiento: manifiestos, prompts, tools, tabla de precios y prompt del juez.</summary>
public sealed class Repositorio
{
    public Dictionary<string, Manifiesto> Manifiestos { get; } = [];
    public string RaizPrompts { get; }
    public string PromptJuezId => "juez@1.0.0";
    public string PromptJuez { get; }
    public string PreciosVersion { get; }
    readonly Dictionary<string, (double entrada, double salida, double cache)> precios = [];

    public Repositorio(string raiz)
    {
        RaizPrompts = Path.Combine(raiz, "prompts");
        PromptJuez = File.ReadAllText(Path.Combine(RaizPrompts, PromptJuezId + ".md")).Trim();
        var tabla = J.LeerObjeto(File.ReadAllText(Path.Combine(RaizPrompts, "precios-2026-12-01.json")));
        PreciosVersion = tabla.Str("version");
        foreach (var (modelo, v) in tabla.O("modelos") ?? [])
            if (v is Dict p) precios[modelo] = (p.D("entrada"), p.D("salida"), p.D("cache"));

        var yaml = new DeserializerBuilder().Build();
        foreach (var archivo in Directory.GetFiles(Path.Combine(raiz, "manifiestos"), "*.yaml").Order())
        {
            var texto = File.ReadAllText(archivo);
            var d = Convertir(yaml.Deserialize<object>(texto)) as Dict ?? [];
            var modelo = d.O("modelo") ?? [];
            var modelos = new List<ModeloRef> { Ref(modelo.O("principal")) };
            modelos.AddRange(modelo.Ds("fallback").Select(Ref));
            var prompts = d.O("prompts") ?? [];
            var promptId = prompts.Str("sistema");
            var toolsId = prompts.Str("tools");
            var prompt = File.ReadAllText(Path.Combine(RaizPrompts, promptId + ".md")).Trim();
            var tools = File.ReadAllText(Path.Combine(RaizPrompts, toolsId + ".json"));
            var config = d.O("config") ?? [];
            var rag = d.O("rag") ?? [];
            // El hash cubre el manifiesto y todo lo que referencia: si cambia una coma del prompt, cambia la versión efectiva.
            var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(texto + prompt + tools)))[..12];
            var m = new Manifiesto
            {
                Version = d.Str("version"), Agente = d.Str("agente"), Descripcion = d.Str("descripcion"), Fecha = d.Str("fecha"),
                Yaml = texto, Hash = hash, Modelos = modelos, PromptId = promptId, Prompt = prompt, ToolsId = toolsId,
                Tools = (J.Leer(tools) as List<object?> ?? []).OfType<Dict>().ToList(),
                Temperatura = Num(config.G("temperatura")), MaxPasos = (int)Num(config.G("max_pasos"), 6), MaxTokens = (int)Num(config.G("max_tokens"), 400),
                TopK = (int)Num(rag.G("top_k"), 3), Indice = rag.Str("indice"), Embeddings = rag.Str("embeddings"),
                Precios = d.Str("precios"), Guardrails = d.O("guardrails") ?? [],
            };
            Manifiestos[m.Version] = m;
        }
    }

    public Manifiesto Manifiesto(string version) =>
        Manifiestos.TryGetValue(version, out var m) ? m : throw new ErrorHttp(404, $"No existe la versión {version}");

    /// <summary>Costo en USD según la tabla de precios versionada.</summary>
    public double Costo(string modelo, long entrada, long salida, long cache)
    {
        if (!precios.TryGetValue(modelo, out var p)) return 0;
        return ((entrada - cache) * p.entrada + cache * p.cache + salida * p.salida) / 1_000_000.0;
    }

    static ModeloRef Ref(Dict? d) => new(d?.Str("proveedor") ?? "ollama", d?.Str("modelo") ?? "qwen3.5:4b");

    static double Num(object? v, double def = 0) =>
        v is string s && double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var x) ? x : J.Num(v) ?? def;

    /// <summary>YamlDotNet devuelve Dictionary&lt;object, object&gt; y List&lt;object&gt;: se pasan a Dict y listas.</summary>
    static object? Convertir(object? o) => o switch
    {
        IDictionary<object, object?> m => new Dict(m.ToDictionary(kv => kv.Key.ToString()!, kv => Convertir(kv.Value))),
        IList<object?> l => l.Select(Convertir).ToList(),
        _ => o,
    };
}
