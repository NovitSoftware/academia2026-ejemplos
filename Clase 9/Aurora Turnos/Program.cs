// Centro Médico Aurora · Turnos (Módulo 5 · Clase 9).
// Sistema de turnos con un agente que trabaja por detrás: el modelo local se encarga de todo lo clínico
// (órdenes, resultados) y NVIDIA de lo administrativo (recordatorios, reprogramaciones), con datos seudonimizados.
using Aurora.Agente;
using Aurora.Api;
using Aurora.Datos;
using MesaYa.Comun;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;

var builder = WebApplication.CreateBuilder(args);
// La clave real de NVIDIA va en appsettings.Local.json (no se versiona). La variable de entorno NVIDIA_API_KEY tiene prioridad.
builder.Configuration.AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: false);
builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning).AddFilter("Microsoft.EntityFrameworkCore", LogLevel.Warning);

var rutaBase = Path.GetFullPath(builder.Configuration["Base"] ?? "datos/aurora.db");
Directory.CreateDirectory(Path.GetDirectoryName(rutaBase)!);
builder.Services.AddDbContext<Db>(o => o.UseSqlite($"Data Source={rutaBase};Default Timeout=30"));
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(o =>
{
    o.Cookie.Name = "aurora";
    o.Cookie.HttpOnly = true;
    o.Cookie.SameSite = SameSiteMode.Strict;
    o.ExpireTimeSpan = TimeSpan.FromHours(8);
    o.SlidingExpiration = true;
    // Es una API: sin sesión responde 401, no redirige a una página de login.
    o.Events.OnRedirectToLogin = c => { c.Response.StatusCode = 401; return Task.CompletedTask; };
    o.Events.OnRedirectToAccessDenied = c => { c.Response.StatusCode = 403; return Task.CompletedTask; };
});
builder.Services.AddAuthorization();
builder.Services.AddSingleton<Router>();
builder.Services.AddHostedService<Trabajador>();
builder.Services.AddHostedService<Cartero>();

var app = builder.Build();
Cliente.Instancia.Configurar(app.Configuration);

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<Db>();
    db.Database.EnsureCreated();
    db.Database.ExecuteSqlRaw("PRAGMA journal_mode=WAL;");  // lecturas y escrituras concurrentes (la API y el agente)
    Semilla.Cargar(db);
}

// Errores con código HTTP → {"detail": "..."}.
app.Use(async (c, next) =>
{
    try { await next(); }
    catch (ErrorHttp e) { c.Response.StatusCode = e.Codigo; await c.Response.WriteAsJsonAsync(new { detail = e.Message }); }
});
app.UseAuthentication();
app.UseAuthorization();

var estaticos = Directory.Exists("static") ? Path.GetFullPath("static") : Path.Combine(AppContext.BaseDirectory, "static");
var ejemplos = Path.Combine(Path.GetDirectoryName(rutaBase)!, "ejemplos");
Ejemplos.Generar(ejemplos, app.Logger);
app.UseStaticFiles(new StaticFileOptions { FileProvider = new PhysicalFileProvider(estaticos), RequestPath = "/static" });
app.UseStaticFiles(new StaticFileOptions { FileProvider = new PhysicalFileProvider(ejemplos), RequestPath = "/ejemplos" });
app.MapGet("/api/ejemplos", () => Http.Json(Ejemplos.Lista.Where(e => File.Exists(Path.Combine(ejemplos, e.archivo)))
    .Select(e => new Dict { ["archivo"] = e.archivo, ["descripcion"] = e.descripcion }).ToList()));
app.MapGet("/", () => Results.File(Path.Combine(estaticos, "index.html"), "text/html; charset=utf-8"));

Endpoints.Mapear(app);
app.Run();
