// Vidriera (Módulo 5 · Clase 10): una tienda online donde un agente responde las preguntas de los compradores.
// La clase trata de observar, evaluar, versionar y poner en producción ese agente: trazas gen_ai.*, costo por respuesta,
// juez online, dataset de evaluación con pass^k, manifiestos versionados, sombra, canary y rollback.
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using OpenTelemetry.Exporter;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Vidriera.Agente;
using Vidriera.Api;
using Vidriera.Comun;
using Vidriera.Datos;
using Vidriera.Servicios;

var builder = WebApplication.CreateBuilder(args);
// La clave real de NVIDIA va en appsettings.Local.json (no se versiona). La variable de entorno NVIDIA_API_KEY tiene prioridad.
builder.Configuration.AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: false);
builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning).AddFilter("Microsoft.EntityFrameworkCore", LogLevel.Warning);

var rutaBase = Path.GetFullPath(builder.Configuration["Base"] ?? "datos/vidriera.db");
Directory.CreateDirectory(Path.GetDirectoryName(rutaBase)!);
builder.Services.AddDbContext<Db>(o => o.UseSqlite($"Data Source={rutaBase};Default Timeout=30"));

// ---------- OpenTelemetry: trazas, métricas y logs por OTLP (a grafana/otel-lgtm) ----------
var otlp = new Uri((builder.Configuration["Telemetria:Otlp"] ?? "http://localhost:4328").TrimEnd('/'));
void Exportador(OtlpExporterOptions o, string ruta) { o.Endpoint = new Uri(otlp, ruta); o.Protocol = OtlpExportProtocol.HttpProtobuf; }
builder.Services.AddOpenTelemetry()
    .ConfigureResource(r => r.AddService("vidriera", serviceVersion: "tienda").AddAttributes([new("deployment.environment.name", "clase")]))
    .WithTracing(t => t.AddSource(Tel.Nombre)
        .AddAspNetCoreInstrumentation(o => o.Filter = c => c.Request.Path.StartsWithSegments("/api/tienda") && c.Request.Method == "POST")
        .AddOtlpExporter(o => Exportador(o, "/v1/traces")))
    .WithMetrics(m => m.AddMeter(Tel.Nombre).AddOtlpExporter((o, lector) =>
    {
        Exportador(o, "/v1/metrics");
        lector.PeriodicExportingMetricReaderOptions.ExportIntervalMilliseconds = 10_000;
        lector.TemporalityPreference = MetricReaderTemporalityPreference.Cumulative;
    }));
builder.Logging.AddOpenTelemetry(l =>
{
    l.IncludeScopes = true;
    l.IncludeFormattedMessage = true;
    l.AddOtlpExporter(o => Exportador(o, "/v1/logs"));
});

var raiz = Directory.Exists("manifiestos") ? Directory.GetCurrentDirectory() : AppContext.BaseDirectory;
builder.Services.AddSingleton(new Repositorio(raiz));
builder.Services.AddSingleton<Router>();
builder.Services.AddSingleton<IndicePoliticas>();
builder.Services.AddSingleton<AgenteVidriera>();
builder.Services.AddSingleton<Juez>();
builder.Services.AddSingleton<Despliegues>();
builder.Services.AddSingleton<Evaluaciones>();
builder.Services.AddSingleton<Timbre>();
builder.Services.AddSingleton<Trafico>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<Trafico>());
builder.Services.AddHostedService<Cola>();
builder.Services.AddHostedService<JuezOnline>();
builder.Services.AddHostedService<MonitorCanary>();

var app = builder.Build();
Cliente.Instancia.Configurar(app.Configuration);

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<Db>();
    db.Database.EnsureCreated();
    db.Database.ExecuteSqlRaw("PRAGMA journal_mode=WAL;");  // lecturas y escrituras concurrentes (la API, la cola y el juez)
    Catalogo.Cargar(db);
    await app.Services.GetRequiredService<Despliegues>().Cargar(db);
    await app.Services.GetRequiredService<Trafico>().Cargar(db);
    app.Services.GetRequiredService<Router>().NvidiaActivo = await db.Ajuste("nvidia_activo") != "false";
    // Una evaluación que quedó corriendo cuando se cortó la aplicación ya no va a terminar.
    await db.Corridas.Where(c => c.Estado == "corriendo").ExecuteUpdateAsync(s => s.SetProperty(c => c.Estado, "cancelada"));
    await app.Services.GetRequiredService<IndicePoliticas>().Cargar(await db.Politicas.AsNoTracking().ToListAsync());
}

app.Use(async (c, next) =>
{
    try { await next(); }
    catch (ErrorHttp e) { c.Response.StatusCode = e.Codigo; await c.Response.WriteAsJsonAsync(new { detail = e.Message }); }
});

var estaticos = Path.Combine(raiz, "static");
// Sin caché: el navegador revalida siempre (con ETag, así que si no cambió responde 304). Evita quedarse con una página
// a medio cargar de cuando la aplicación estaba detenida, o con un app.js viejo después de un cambio.
app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = new PhysicalFileProvider(estaticos), RequestPath = "/static",
    OnPrepareResponse = c => c.Context.Response.Headers.CacheControl = "no-cache",
});
app.MapGet("/", (HttpContext c) =>
{
    c.Response.Headers.CacheControl = "no-cache";
    return Results.File(Path.Combine(estaticos, "index.html"), "text/html; charset=utf-8");
});
Endpoints.Mapear(app);

var nvidia = Cliente.Instancia.Proveedor("nvidia");
app.Logger.LogInformation("Vidriera lista · NVIDIA: {Origen} · OTLP: {Otlp}", nvidia.OrigenClave, otlp);
app.Run();
