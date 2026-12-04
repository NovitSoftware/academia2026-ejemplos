using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Vidriera.Agente;
using Vidriera.Comun;
using Vidriera.Datos;

namespace Vidriera.Servicios;

/// <summary>Despierta a la cola cuando llega una pregunta (además, la cola revisa cada segundo).</summary>
public sealed class Timbre
{
    readonly SemaphoreSlim s = new(0);
    public void Tocar() { if (s.CurrentCount < 10) s.Release(); }
    public Task Esperar(TimeSpan max, CancellationToken ct) => s.WaitAsync(max, ct);
}

public static class Tienda
{
    /// <summary>
    /// Guarda la pregunta en la cola con el contexto de la traza actual (el pedido HTTP o el generador de tráfico):
    /// la ejecución del agente queda como hija de ese span aunque pase por la cola.
    /// </summary>
    public static async Task<Pregunta> CrearPregunta(Db db, Timbre timbre, string productoId, string comprador, string texto, string origen)
    {
        texto = texto.Trim();
        if (texto.Length is < 3 or > 400) throw new ErrorHttp(400, "La pregunta tiene que tener entre 3 y 400 caracteres.");
        if (!await db.Productos.AnyAsync(p => p.Id == productoId)) throw new ErrorHttp(404, "No existe la publicación.");
        using var span = Tel.Fuente.StartActivity("encolar pregunta", ActivityKind.Producer);
        var p = new Pregunta { ProductoId = productoId, Comprador = string.IsNullOrWhiteSpace(comprador) ? "Comprador" : comprador.Trim(), Texto = texto, Origen = origen, Traceparent = Tel.Traceparent(span) };
        db.Preguntas.Add(p);
        await db.SaveChangesAsync();
        span?.SetTag("gen_ai.conversation.id", p.Codigo);
        span?.SetTag("vidriera.origen", origen);
        timbre.Tocar();
        return p;
    }
}

/// <summary>
/// La cola de preguntas: toma las pendientes, elige la versión según el despliegue, ejecuta el agente y publica
/// (o deriva al vendedor). Si hay una versión en sombra, la ejecuta con la misma pregunta sin publicar.
/// </summary>
public sealed class Cola(IServiceScopeFactory scopes, AgenteVidriera agente, Repositorio repo, Despliegues despliegues, Timbre timbre, ILogger<Cola> log) : BackgroundService
{
    const int Paralelo = 2;

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        await using (var scope = scopes.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<Db>();
            // Lo que quedó a medias si la aplicación se cortó vuelve a la cola.
            await db.Preguntas.Where(p => p.Estado == "procesando").ExecuteUpdateAsync(s => s.SetProperty(p => p.Estado, "pendiente"), ct);
        }
        var slots = new SemaphoreSlim(Paralelo);
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await slots.WaitAsync(ct);
                var id = await Tomar(ct);
                if (id == null) { slots.Release(); await timbre.Esperar(TimeSpan.FromSeconds(1), ct); continue; }
                _ = Task.Run(async () =>
                {
                    try { await Procesar(id.Value, ct); }
                    catch (Exception e) when (e is not OperationCanceledException) { log.LogError("Pregunta {Id}: {Error}", id, e.Message); }
                    finally { slots.Release(); }
                }, ct);
            }
            catch (OperationCanceledException) { }
        }
    }

    async Task<long?> Tomar(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<Db>();
        var id = await db.Preguntas.Where(p => p.Estado == "pendiente").OrderBy(p => p.Id).Select(p => (long?)p.Id).FirstOrDefaultAsync(ct);
        if (id == null) return null;
        var n = await db.Preguntas.Where(p => p.Id == id && p.Estado == "pendiente").ExecuteUpdateAsync(s => s.SetProperty(p => p.Estado, "procesando"), ct);
        return n == 1 ? id : null;
    }

    async Task Procesar(long id, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<Db>();
        var p = await db.Preguntas.FirstAsync(x => x.Id == id, ct);
        var (version, canary, sombra) = despliegues.Elegir(p.Id);
        var m = repo.Manifiesto(version);
        var ej = await agente.Ejecutar(m, p.ProductoId, p.Texto, "produccion", p.Codigo, Tel.Padre(p.Traceparent), ct);
        ej.PreguntaId = p.Id;
        if (ej.Decision == "respondida" && despliegues.Muestrear(p.Id)) ej.JuezEstado = "pendiente";
        db.Ejecuciones.Add(ej);
        await db.SaveChangesAsync(ct);

        p.EjecucionId = ej.Id;
        p.Version = version;
        var actor = $"agente vidriera@{version}" + (canary ? " (canary)" : "");
        if (ej.Decision == "respondida")
        {
            p.Estado = "respondida"; p.Respuesta = ej.Respuesta; p.RespondidaPor = "asistente"; p.Respondida = DateTime.Now;
            db.Auditoria.Add(new Auditoria { Actor = actor, Accion = "publicar_respuesta", Objeto = p.Codigo, Detalle = Texto.Corte(ej.Respuesta ?? "", 200), TraceId = ej.TraceId });
        }
        else
        {
            p.Estado = "derivada";
            p.MotivoDerivacion = ej.Motivo;
            db.Auditoria.Add(new Auditoria { Actor = actor, Accion = ej.Decision == "bloqueada" ? "bloquear_y_derivar" : "derivar_al_vendedor", Objeto = p.Codigo, Detalle = ej.Motivo ?? "", TraceId = ej.TraceId });
        }
        await db.SaveChangesAsync(ct);

        if (sombra != null)
        {
            var es = await agente.Ejecutar(repo.Manifiesto(sombra), p.ProductoId, p.Texto, "sombra", p.Codigo, Tel.Padre(p.Traceparent), ct);
            es.PreguntaId = p.Id;
            if (es.Decision == "respondida") es.JuezEstado = "pendiente";
            db.Ejecuciones.Add(es);
            await db.SaveChangesAsync(ct);
        }
    }
}

/// <summary>El juez online: evalúa las respuestas muestreadas de producción y todas las de sombra.</summary>
public sealed class JuezOnline(IServiceScopeFactory scopes, Juez juez, ILogger<JuezOnline> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<Db>();
                var ej = await db.Ejecuciones.Where(e => e.JuezEstado == "pendiente" && e.Rol != "evaluacion").OrderBy(e => e.Id).FirstOrDefaultAsync(ct);
                if (ej == null) { await Task.Delay(1500, ct); continue; }
                var titulo = await db.Productos.Where(p => p.Id == ej.ProductoId).Select(p => p.Titulo).FirstAsync(ct);
                try
                {
                    var v = await juez.Juzgar(ej, titulo, null, ct, soloPrincipal: true);
                    ej.JuezOk = v.B("correcta"); ej.JuezJson = J.Serializar(v); ej.JuezEstado = "hecho";
                    Tel.Juez.Add(1, Tel.Etiquetas(("vidriera.version", ej.Version), ("vidriera.rol", ej.Rol), ("veredicto", ej.JuezOk == true ? "correcta" : "incorrecta")));
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    // Sin juez disponible (NVIDIA apagado, sin cuota o caído): se reintenta más tarde, hasta 5 veces.
                    var intentos = J.LeerObjeto(ej.JuezJson ?? "{}").I("intentos") + 1;
                    ej.JuezEstado = intentos >= 5 ? "error" : "pendiente";
                    ej.JuezJson = J.Serializar(new Dict { ["error"] = e.Message, ["intentos"] = intentos });
                    await db.SaveChangesAsync(ct);
                    log.LogWarning("Juez online en espera ({Intentos}/5): {Error}", intentos, e.Message);
                    await Task.Delay(TimeSpan.FromSeconds(20), ct);
                    continue;
                }
                await db.SaveChangesAsync(ct);
            }
            catch (OperationCanceledException) { }
            catch (Exception e) { log.LogError("Juez online: {Error}", e.Message); await Task.Delay(3000, ct); }
        }
    }
}

/// <summary>Generador de compradores: manda preguntas del banco a la tienda a un ritmo fijo, como tráfico real.</summary>
public sealed class Trafico(IServiceScopeFactory scopes, Timbre timbre, ILogger<Trafico> log) : BackgroundService
{
    public volatile bool Activo;
    public volatile int IntervaloS = 8;
    public int Enviadas;

    public async Task Cargar(Db db)
    {
        var d = J.LeerObjeto(await db.Ajuste("trafico") ?? "{}");
        Activo = d.B("activo");
        IntervaloS = Math.Clamp(d.I("intervalo_s", 8), 2, 120);
    }

    public Task Guardar(Db db) => db.Ajustar("trafico", J.Serializar(new Dict { ["activo"] = Activo, ["intervalo_s"] = IntervaloS }));

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        var recientes = new Queue<int>();
        while (!ct.IsCancellationRequested)
        {
            try
            {
                // Intervalo con ±30 % de variación, para que no llegue como un metrónomo.
                await Task.Delay(TimeSpan.FromSeconds(IntervaloS * (0.7 + Random.Shared.NextDouble() * 0.6)), ct);
                if (!Activo) continue;
                await using var scope = scopes.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<Db>();
                // No mandar más si la cola ya está atrasada: el generador no tiene que tapar al agente.
                if (await db.Preguntas.CountAsync(p => p.Estado == "pendiente", ct) >= 6) continue;
                int i;
                do i = Random.Shared.Next(BancoPreguntas.Preguntas.Length); while (recientes.Contains(i));
                recientes.Enqueue(i); if (recientes.Count > 25) recientes.Dequeue();
                var (producto, texto) = BancoPreguntas.Preguntas[i];
                var quien = BancoPreguntas.Compradores[Random.Shared.Next(BancoPreguntas.Compradores.Length)];
                Activity.Current = null;  // cada pregunta del generador es una traza nueva
                await Tienda.CrearPregunta(db, timbre, producto, quien, texto, "trafico");
                Interlocked.Increment(ref Enviadas);
            }
            catch (OperationCanceledException) { }
            catch (Exception e) { log.LogError("Tráfico: {Error}", e.Message); }
        }
    }
}
