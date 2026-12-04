using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace Vidriera.Agente;

/// <summary>
/// Spans y métricas del agente con las convenciones semánticas de GenAI de OpenTelemetry (gen_ai.*),
/// más atributos propios de la tienda con el prefijo vidriera.* (versión, rol, decisión, costo).
/// </summary>
public static class Tel
{
    public const string Nombre = "Vidriera.Agente";
    public static readonly ActivitySource Fuente = new(Nombre);
    public static readonly Meter Medidor = new(Nombre);

    // Convenciones GenAI
    public static readonly Histogram<long> Tokens = Medidor.CreateHistogram<long>("gen_ai.client.token.usage", "{token}",
        "Tokens por llamada al modelo", advice: new InstrumentAdvice<long> { HistogramBucketBoundaries = [16, 64, 256, 1024, 4096, 16384, 65536] });
    public static readonly Histogram<double> DuracionLlamada = Medidor.CreateHistogram<double>("gen_ai.client.operation.duration", "s",
        "Duración de cada llamada al modelo", advice: new InstrumentAdvice<double> { HistogramBucketBoundaries = [0.1, 0.25, 0.5, 1, 2, 4, 8, 16, 32, 64] });

    // Propias de la tienda
    public static readonly Counter<long> Preguntas = Medidor.CreateCounter<long>("vidriera.preguntas", "{pregunta}", "Ejecuciones del agente por versión, rol y decisión");
    public static readonly Histogram<double> DuracionPregunta = Medidor.CreateHistogram<double>("vidriera.pregunta.duracion", "s",
        "Tiempo total del agente por pregunta", advice: new InstrumentAdvice<double> { HistogramBucketBoundaries = [0.5, 1, 2, 3, 5, 8, 12, 20, 30, 60] });
    public static readonly Counter<double> Costo = Medidor.CreateCounter<double>("vidriera.costo", "USD", "Costo de las llamadas al modelo");
    public static readonly Counter<long> Pasos = Medidor.CreateCounter<long>("vidriera.pasos", "{paso}", "Llamadas al modelo y a tools");
    public static readonly Counter<long> Fallbacks = Medidor.CreateCounter<long>("vidriera.fallback", "{llamada}", "Llamadas que resolvió un modelo de fallback");
    public static readonly Counter<long> Guardrails = Medidor.CreateCounter<long>("vidriera.guardrail", "{evento}", "Bloqueos de guardrails y redacciones del DLP");
    public static readonly Counter<long> Juez = Medidor.CreateCounter<long>("vidriera.juez", "{veredicto}", "Veredictos del juez online");
    public static readonly Counter<long> Feedback = Medidor.CreateCounter<long>("vidriera.feedback", "{respuesta}", "Lo que hizo el vendedor con cada respuesta del asistente");

    public static TagList Etiquetas(params (string k, object? v)[] t)
    {
        var l = new TagList();
        foreach (var (k, v) in t) l.Add(k, v);
        return l;
    }

    /// <summary>Contexto padre a partir de un traceparent guardado (la traza sigue a través de la cola).</summary>
    public static ActivityContext Padre(string? traceparent) =>
        traceparent != null && ActivityContext.TryParse(traceparent, null, out var c) ? c : default;

    public static string? Traceparent(Activity? a) => a == null ? null : $"00-{a.TraceId}-{a.SpanId}-01";
}
