using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;

namespace Vidriera.Comun;

/// <summary>Error con código HTTP. Se responde como {"detail": "..."}.</summary>
public sealed class ErrorHttp(int codigo, string detalle) : Exception(detalle)
{
    public int Codigo { get; } = codigo;
}

/// <summary>Un proveedor con API compatible con OpenAI: Ollama local o la nube de NVIDIA.</summary>
public sealed class Proveedor
{
    public required string Id { get; init; }
    public required string Nombre { get; init; }
    /// <summary>URL base, con el /v1 incluido.</summary>
    public required string Url { get; init; }
    public bool Local { get; init; }
    public string? Clave { get; init; }
    public string OrigenClave { get; init; } = "";
    public bool TieneClave => Local || !string.IsNullOrEmpty(Clave);

    /// <summary>Lo que se muestra en la interfaz: nunca el valor de la clave.</summary>
    public Dict Publico() => new()
    {
        ["id"] = Id, ["nombre"] = Nombre, ["url"] = Url, ["local"] = Local,
        ["tiene_clave"] = TieneClave, ["origen_clave"] = OrigenClave,
    };
}

/// <summary>El proveedor respondió con error. Trae el pedido para mostrarlo igual.</summary>
public sealed class ErrorProveedor(int estado, string detalle, Dict resultado) : Exception(detalle)
{
    public int Estado { get; } = estado;
    public Dict Resultado { get; } = resultado;
}

/// <summary>Un pedido de chat, igual para cualquier proveedor.</summary>
public sealed class Pedido
{
    public required Proveedor Proveedor { get; init; }
    public required string Modelo { get; init; }
    public required List<Dict> Mensajes { get; init; }
    public int MaxTokens { get; init; } = 500;
    public double Temperatura { get; init; } = 0;
    /// <summary>JSON Schema de la respuesta (structured output).</summary>
    public Dict? Esquema { get; init; }
    public List<Dict>? Tools { get; init; }
    public int TimeoutS { get; init; } = 120;
}

/// <summary>
/// Cliente único para los dos proveedores: el mismo endpoint /chat/completions, cambian la URL, la clave y el modelo.
/// Versión recortada del cliente de la Clase 7. Sin clave de NVIDIA responde 401 sin salir a la red:
/// el agente lo trata como proveedor no disponible y usa el fallback del manifiesto.
/// </summary>
public sealed class Cliente
{
    public static readonly Cliente Instancia = new();

    public Dictionary<string, Proveedor> Proveedores { get; } = [];

    readonly HttpClient http = new(new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(5) }) { Timeout = Timeout.InfiniteTimeSpan };

    /// <summary>
    /// Lee los proveedores de la configuración. La clave de NVIDIA sale primero de la variable de entorno
    /// NVIDIA_API_KEY y, si no está, de Proveedores:nvidia:ApiKey (appsettings.json o appsettings.Local.json).
    /// </summary>
    public void Configurar(IConfiguration config)
    {
        var ollama = Environment.GetEnvironmentVariable("OLLAMA_URL") is { Length: > 0 } u
            ? u.TrimEnd('/') + "/v1" : config["Proveedores:ollama:Url"] ?? "http://localhost:11434/v1";
        Proveedores["ollama"] = new Proveedor { Id = "ollama", Nombre = "Ollama local", Url = ollama.TrimEnd('/'), Local = true, OrigenClave = "no hace falta" };

        var entorno = Environment.GetEnvironmentVariable("NVIDIA_API_KEY");
        var archivo = config["Proveedores:nvidia:ApiKey"];
        if (archivo == "nvapi-...") archivo = null;  // el valor de appsettings.Local.ejemplo.json no es una clave
        var (clave, origen) = !string.IsNullOrWhiteSpace(entorno) ? (entorno.Trim(), "variable de entorno NVIDIA_API_KEY")
            : !string.IsNullOrWhiteSpace(archivo) ? (archivo.Trim(), "appsettings (Proveedores:nvidia:ApiKey)")
            : (null, "sin clave");
        Proveedores["nvidia"] = new Proveedor
        {
            Id = "nvidia", Nombre = "NVIDIA", Url = (config["Proveedores:nvidia:Url"] ?? "https://integrate.api.nvidia.com/v1").TrimEnd('/'),
            Clave = clave, OrigenClave = origen,
        };
    }

    public Proveedor Proveedor(string id) =>
        Proveedores.TryGetValue(id, out var p) ? p : throw new ErrorHttp(400, $"Proveedor desconocido: {id}");

    static Dict Cuerpo(Pedido p, bool conEstructura)
    {
        var cuerpo = new Dict
        {
            ["model"] = p.Modelo, ["messages"] = p.Mensajes, ["max_tokens"] = p.MaxTokens, ["temperature"] = p.Temperatura,
            ["reasoning_effort"] = "none",  // qwen3.5 y Nemotron razonan por defecto: acá no hace falta
        };
        if (p.Tools is { Count: > 0 }) cuerpo["tools"] = p.Tools;
        if (p.Esquema != null && conEstructura)
            cuerpo["response_format"] = new Dict
            {
                ["type"] = "json_schema",
                ["json_schema"] = new Dict { ["name"] = "respuesta", ["strict"] = true, ["schema"] = p.Esquema },
            };
        return cuerpo;
    }

    /// <summary>Si el proveedor no acepta el esquema, se pide el JSON en el prompt (sin garantía).</summary>
    static Pedido SinEstructura(Pedido p)
    {
        var mensajes = p.Mensajes.Select(m => new Dict(m)).ToList();
        var pista = "Respondé solo con un objeto JSON que cumpla este esquema, sin texto alrededor: " + J.Serializar(p.Esquema);
        if (mensajes.Count > 0 && mensajes[0].Str("role") == "system") mensajes[0]["content"] = mensajes[0].Str("content") + "\n\n" + pista;
        else mensajes.Insert(0, new Dict { ["role"] = "system", ["content"] = pista });
        return new Pedido
        {
            Proveedor = p.Proveedor, Modelo = p.Modelo, Mensajes = mensajes, MaxTokens = p.MaxTokens, Temperatura = p.Temperatura,
            Esquema = p.Esquema, Tools = p.Tools, TimeoutS = p.TimeoutS,
        };
    }

    /// <summary>El request tal como sale, para mostrarlo: la clave tapada.</summary>
    static Dict Mostrable(Proveedor prov, Dict cuerpo)
    {
        var encabezados = new Dict { ["Content-Type"] = "application/json" };
        if (!prov.Local) encabezados["Authorization"] = prov.TieneClave ? "Bearer ••••••••" : "(falta la clave)";
        return new Dict
        {
            ["metodo"] = "POST", ["url"] = prov.Url + "/chat/completions", ["encabezados"] = encabezados,
            ["origen_clave"] = prov.OrigenClave, ["cuerpo"] = J.Leer(J.Serializar(cuerpo)),
        };
    }

    /// <summary>
    /// Devuelve {proveedor, modelo, respondio, simulado, texto, tool_calls, tool_calls_crudas, tokens_entrada, tokens_salida, ms, request}.
    /// Si el proveedor responde con error lanza ErrorProveedor con el mismo resultado.
    /// </summary>
    public async Task<Dict> Completar(Pedido p)
    {
        try { return await CompletarUnaVez(p, conEstructura: true); }
        catch (ErrorProveedor e) when (e.Estado == 400 && p.Esquema != null && !p.Proveedor.Local)
        {
            return await CompletarUnaVez(SinEstructura(p), conEstructura: false);
        }
    }

    async Task<Dict> CompletarUnaVez(Pedido p, bool conEstructura)
    {
        var prov = p.Proveedor;
        var cuerpo = Cuerpo(p, conEstructura);
        var resultado = new Dict
        {
            ["proveedor"] = prov.Id, ["modelo"] = p.Modelo, ["respondio"] = p.Modelo,
            ["request"] = Mostrable(prov, cuerpo),
        };

        if (!prov.TieneClave)
        {
            resultado["estado"] = 401L;
            resultado["error"] = "Falta la clave de NVIDIA (NVIDIA_API_KEY o Proveedores:nvidia:ApiKey).";
            throw new ErrorProveedor(401, resultado.Str("error"), resultado);
        }
        var destino = prov;
        var cuerpoEnvio = cuerpo;

        using var pedido = new HttpRequestMessage(HttpMethod.Post, destino.Url + "/chat/completions")
        {
            Content = new StringContent(J.Serializar(cuerpoEnvio), Encoding.UTF8, "application/json"),
        };
        if (!destino.Local) pedido.Headers.Authorization = new("Bearer", destino.Clave);

        using var corte = new CancellationTokenSource(TimeSpan.FromSeconds(p.TimeoutS));
        var reloj = Stopwatch.StartNew();
        HttpResponseMessage r;
        try { r = await http.SendAsync(pedido, corte.Token); }
        catch (Exception e) when (e is TaskCanceledException or HttpRequestException)
        {
            resultado["estado"] = e is TaskCanceledException ? 408L : 503L;
            resultado["error"] = e is TaskCanceledException ? $"Timeout: sin respuesta en {p.TimeoutS} s" : $"No se pudo conectar: {e.Message}";
            resultado["ms"] = reloj.ElapsedMilliseconds;
            throw new ErrorProveedor(resultado.I("estado"), resultado.Str("error"), resultado);
        }
        using var _ = r;
        var texto = await r.Content.ReadAsStringAsync();
        resultado["ms"] = reloj.ElapsedMilliseconds;
        if ((int)r.StatusCode >= 400)
        {
            resultado["estado"] = (long)r.StatusCode;
            resultado["error"] = $"{(int)r.StatusCode} {r.ReasonPhrase} · {Texto.Corte(texto, 240)}";
            throw new ErrorProveedor((int)r.StatusCode, resultado.Str("error"), resultado);
        }

        var d = J.LeerObjeto(texto);
        var mensaje = d.Ds("choices").FirstOrDefault()?.O("message") ?? new Dict();
        var llamadas = mensaje.Ds("tool_calls").Select(t =>
        {
            var f = t.O("function") ?? new Dict();
            object? args;
            try { args = J.Leer(f.Str("arguments", "{}")); }
            catch (System.Text.Json.JsonException) { args = new Dict(); }
            return new Dict { ["nombre"] = f.Str("name"), ["argumentos"] = args as Dict ?? new Dict() };
        }).ToList();
        // Las llamadas tal cual vinieron: hacen falta para devolverle al modelo el resultado de cada tool.
        var crudas = mensaje.Ds("tool_calls").Select((t, i) => new Dict(t) { ["id"] = t.S("id") ?? $"call_{i}" }).ToList();
        var uso = d.O("usage");
        // Algunos modelos dejan el contenido entre etiquetas de razonamiento: se descartan.
        var contenido = Regex.Replace(mensaje.Str("content"), "<think>.*?</think>", "", RegexOptions.Singleline).Trim();
        var primera = d.Ds("choices").FirstOrDefault();
        return resultado.Con(new Dict
        {
            ["estado"] = 200L, ["texto"] = contenido, ["tool_calls"] = llamadas, ["tool_calls_crudas"] = crudas,
            ["respondio"] = d.S("model") ?? p.Modelo, ["finish_reason"] = primera?.S("finish_reason") ?? "",
            ["tokens_cache"] = uso?.O("prompt_tokens_details")?.G("cached_tokens") ?? 0L,
            ["tokens_entrada"] = uso?.G("prompt_tokens") ?? (long)(J.Serializar(p.Mensajes).Length / 4),
            ["tokens_salida"] = uso?.G("completion_tokens") ?? (long)(contenido.Length / 4),
        });
    }

    /// <summary>Embeddings de Ollama (/api/embed). Se usan para el índice de políticas.</summary>
    public async Task<List<float[]>> Embeddings(string modelo, List<string> textos)
    {
        var baseUrl = Proveedores["ollama"].Url;
        if (baseUrl.EndsWith("/v1")) baseUrl = baseUrl[..^3];
        using var corte = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var cuerpo = new StringContent(J.Serializar(new Dict { ["model"] = modelo, ["input"] = textos }), Encoding.UTF8, "application/json");
        using var r = await http.PostAsync(baseUrl + "/api/embed", cuerpo, corte.Token);
        r.EnsureSuccessStatusCode();
        var d = J.LeerObjeto(await r.Content.ReadAsStringAsync());
        return (d.G("embeddings") as List<object?> ?? []).Select(v => ((List<object?>)v!).Select(x => (float)J.Num(x)!.Value).ToArray()).ToList();
    }

    /// <summary>¿Responde Ollama? Devuelve los modelos instalados o null.</summary>
    public async Task<List<string>?> ModelosLocales()
    {
        try
        {
            using var corte = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            var baseUrl = Proveedores["ollama"].Url;
            if (baseUrl.EndsWith("/v1")) baseUrl = baseUrl[..^3];
            var d = J.LeerObjeto(await http.GetStringAsync(baseUrl + "/api/tags", corte.Token));
            return d.Ds("models").Select(m => m.Str("name")).ToList();
        }
        catch { return null; }
    }

    public static List<Dict> M(string sistema, string usuario) =>
        [new Dict { ["role"] = "system", ["content"] = sistema }, new Dict { ["role"] = "user", ["content"] = usuario }];
}
