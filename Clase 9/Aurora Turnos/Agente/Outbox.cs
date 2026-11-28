using Aurora.Datos;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.EntityFrameworkCore;
using MimeKit;

namespace Aurora.Agente;

/// <summary>
/// Manda por SMTP los mensajes del outbox. Si el servidor de correo no está, reintenta con backoff y jitter.
/// El Message-Id sale de la clave del mensaje: un reintento después de un envío que sí salió no genera un mail distinto.
/// </summary>
public sealed class Cartero(IServiceScopeFactory scopes, IConfiguration config, ILogger<Cartero> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try { await Enviar(ct); }
            catch (OperationCanceledException) { break; }
            catch (Exception e) { log.LogError(e, "Error en el outbox"); }
            await Task.Delay(3000, ct).ContinueWith(_ => { });
        }
    }

    async Task Enviar(CancellationToken ct)
    {
        await using var s = scopes.CreateAsyncScope();
        var db = s.ServiceProvider.GetRequiredService<Db>();
        var pendientes = await db.Mensajes.Where(m => m.Estado == EstadoMensaje.Pendiente && m.ProximoIntento <= DateTime.Now).OrderBy(m => m.Id).Take(20).ToListAsync(ct);
        if (pendientes.Count == 0) return;
        using var smtp = new SmtpClient();
        try
        {
            await smtp.ConnectAsync(config["Smtp:Host"] ?? "localhost", config.GetValue("Smtp:Puerto", 2525), SecureSocketOptions.None, ct);
        }
        catch (Exception e)
        {
            foreach (var m in pendientes) Fallo(m, $"No se pudo conectar al servidor de correo: {e.Message}");
            await db.SaveChangesAsync(ct);
            return;
        }
        foreach (var m in pendientes)
        {
            try
            {
                var mail = new MimeMessage();
                mail.From.Add(new MailboxAddress("Centro Médico Aurora", config["Smtp:Remitente"] ?? "turnos@aurora-salud.test"));
                mail.To.Add(MailboxAddress.Parse(m.Para));
                mail.Subject = m.Asunto;
                mail.MessageId = $"{m.Clave.Replace(':', '-')}@aurora-salud.test";
                mail.Headers.Add("X-Aurora-Origen", m.Origen + (m.GeneradoPorIa ? " (redactado por IA)" : ""));
                mail.Body = new TextPart("plain") { Text = m.Cuerpo };
                await smtp.SendAsync(mail, ct);
                m.Estado = EstadoMensaje.Enviado;
                m.Enviado = DateTime.Now;
                m.Error = null;
            }
            catch (Exception e) { Fallo(m, e.Message); }
        }
        await smtp.DisconnectAsync(true, ct);
        await db.SaveChangesAsync(ct);
    }

    static void Fallo(Mensaje m, string error)
    {
        m.Intentos++;
        m.Error = error;
        // Backoff exponencial con jitter, con tope de 5 minutos: aguanta una caída del servidor de correo de alrededor de una hora.
        if (m.Intentos >= 20) m.Estado = EstadoMensaje.Error;
        else m.ProximoIntento = DateTime.Now.AddMilliseconds(Random.Shared.Next(1000, Math.Min(300_000, 2000 * (1 << Math.Min(m.Intentos, 10)))));
    }
}
