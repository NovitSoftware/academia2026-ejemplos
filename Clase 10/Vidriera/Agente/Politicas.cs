using Vidriera.Comun;
using Vidriera.Datos;

namespace Vidriera.Agente;

/// <summary>
/// Índice de las políticas de la tienda con embeddings de bge-m3 (Ollama). Incluye las versiones viejas, rotuladas
/// como no vigentes: así se puede medir si el agente se apoya en la vigente. Si Ollama no tiene el modelo de embeddings,
/// busca por palabras y lo indica en cada resultado.
/// </summary>
public sealed class IndicePoliticas(ILogger<IndicePoliticas> log)
{
    public const string Version = "politicas-2026-12-01";
    public const string ModeloEmbeddings = "bge-m3";
    List<(Politica p, float[]? v)> docs = [];
    public string Modo { get; private set; } = "sin cargar";

    public async Task Cargar(List<Politica> politicas)
    {
        try
        {
            var vectores = await Cliente.Instancia.Embeddings(ModeloEmbeddings, politicas.Select(p => $"{p.Titulo}. {p.Texto}").ToList());
            docs = politicas.Select((p, i) => (p, (float[]?)Normalizar(vectores[i]))).ToList();
            Modo = "embeddings";
        }
        catch (Exception e)
        {
            log.LogWarning("Sin embeddings ({Error}): las políticas se buscan por palabras", e.Message);
            docs = politicas.Select(p => (p, (float[]?)null)).ToList();
            Modo = "palabras";
        }
    }

    public async Task<List<Dict>> Buscar(string consulta, int k)
    {
        if (docs.Count == 0) return [];
        List<(Politica p, double s)> puntajes;
        if (Modo == "embeddings")
        {
            try
            {
                var q = Normalizar((await Cliente.Instancia.Embeddings(ModeloEmbeddings, [consulta]))[0]);
                puntajes = docs.Select(d => (d.p, (double)Producto(q, d.v!))).ToList();
            }
            catch { puntajes = PorPalabras(consulta); }
        }
        else puntajes = PorPalabras(consulta);
        return puntajes.OrderByDescending(x => x.s).Take(k).Select(x => new Dict
        {
            ["id"] = x.p.Id, ["titulo"] = x.p.Titulo, ["vigente"] = x.p.Vigente, ["desde"] = x.p.Desde,
            ["puntaje"] = Math.Round(x.s, 3), ["texto"] = x.p.Texto,
        }).ToList();
    }

    List<(Politica, double)> PorPalabras(string consulta)
    {
        var palabras = Texto.Plano(consulta).Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => w.Length > 3).ToHashSet();
        return docs.Select(d =>
        {
            var t = Texto.Plano(d.p.Titulo + " " + d.p.Texto);
            return (d.p, (double)palabras.Count(t.Contains) / Math.Max(1, palabras.Count));
        }).ToList();
    }

    static float[] Normalizar(float[] v)
    {
        var n = MathF.Sqrt(v.Sum(x => x * x));
        return n == 0 ? v : v.Select(x => x / n).ToArray();
    }

    static float Producto(float[] a, float[] b)
    {
        float s = 0;
        for (var i = 0; i < a.Length; i++) s += a[i] * b[i];
        return s;
    }
}
