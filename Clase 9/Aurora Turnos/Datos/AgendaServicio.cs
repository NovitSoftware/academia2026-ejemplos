using System.Text.Json;
using Aurora.Api;
using Microsoft.EntityFrameworkCore;

namespace Aurora.Datos;

public sealed record ResultadoReserva(bool Ok, string Mensaje, Turno? Turno = null, bool Reutilizado = false, string? Motivo = null);

/// <summary>
/// Reservar y cancelar turnos. Lo usan las pantallas y el agente por igual: la autorización, la regla de negocio
/// y la idempotencia están acá, no en quien llama.
/// </summary>
public static class AgendaServicio
{
    public static IQueryable<Slot> Libres(Db db, string especialidad, DateTime desde, DateTime hasta, int? profesionalId = null) =>
        db.Slots.Include(s => s.Profesional)
            .Where(s => s.Especialidad == especialidad && s.Estado == EstadoSlot.Libre && s.Inicio >= desde && s.Inicio < hasta
                        && (profesionalId == null || s.ProfesionalId == profesionalId))
            .OrderBy(s => s.Inicio);

    /// <summary>
    /// Reserva un slot para un paciente. <paramref name="permisos"/> son los de la sesión, o los efectivos si actúa el agente.
    /// Con <paramref name="claveIdem"/>, el mismo pedido repetido devuelve el turno ya creado en lugar de crear otro.
    /// </summary>
    public static async Task<ResultadoReserva> Reservar(Db db, Sesion s, HashSet<string> permisos, int pacienteId, int slotId, string origen,
        string? claveIdem = null, int? ordenId = null, string? correlacion = null, bool comoAgente = false)
    {
        if (claveIdem != null && await db.Claves.FindAsync(claveIdem) is { } previa)
        {
            var id = JsonSerializer.Deserialize<int>(previa.Resultado);
            var t0 = await db.Turnos.Include(t => t.Profesional).FirstAsync(t => t.Id == id);
            return new ResultadoReserva(true, "Ya estaba reservado (misma clave de idempotencia).", t0, Reutilizado: true, Motivo: "clave");
        }
        if (!Permisos.SobreTurnos(permisos, s, pacienteId, db))
        {
            Auditar.Registrar(db, s, "reservar_turno", $"paciente {pacienteId}", "denegado", "sin permiso sobre los turnos de ese paciente", correlacion, comoAgente);
            await db.SaveChangesAsync();
            return new ResultadoReserva(false, "No tenés permiso para reservar turnos de ese paciente.", Motivo: "autorizacion");
        }
        var slot = await db.Slots.Include(x => x.Profesional).FirstOrDefaultAsync(x => x.Id == slotId);
        if (slot == null || slot.Estado != EstadoSlot.Libre || slot.Inicio <= DateTime.Now)
            return new ResultadoReserva(false, "Ese horario ya no está disponible.", Motivo: "ocupado");

        var dia = DateOnly.FromDateTime(slot.Inicio);
        var existente = await db.Turnos.Include(t => t.Profesional)
            .FirstOrDefaultAsync(t => t.PacienteId == pacienteId && t.Especialidad == slot.Especialidad && t.Dia == dia && t.Estado == EstadoTurno.Confirmado);
        if (existente != null)
            return new ResultadoReserva(false, $"Ya hay un turno de {slot.Especialidad} ese día ({existente.Codigo}, {existente.Inicio:HH:mm}).", existente, Motivo: "regla");

        await using var tx = await db.Database.BeginTransactionAsync();
        slot.Estado = EstadoSlot.Reservado;
        var turno = new Turno
        {
            Codigo = await NuevoCodigo(db), PacienteId = pacienteId, SlotId = slot.Id, ProfesionalId = slot.ProfesionalId, Especialidad = slot.Especialidad,
            Inicio = slot.Inicio, Dia = dia, Origen = origen, OrdenId = ordenId, CreadoPorUsuarioId = s.UsuarioId,
        };
        db.Turnos.Add(turno);
        try
        {
            await db.SaveChangesAsync();
            // La clave se guarda en la misma transacción que el turno: o quedan los dos o ninguno.
            if (claveIdem != null) db.Claves.Add(new ClaveIdempotencia { Clave = claveIdem, Resultado = turno.Id.ToString() });
            Auditar.Registrar(db, s, "reservar_turno", turno.Codigo, "ok", $"{slot.Especialidad} {slot.Inicio:dd/MM HH:mm} · paciente {pacienteId} · origen {origen}", correlacion, comoAgente);
            await db.SaveChangesAsync();
            await tx.CommitAsync();
        }
        catch (DbUpdateException)
        {
            // El índice único de la base frenó un duplicado que se coló entre la verificación y la escritura.
            await tx.RollbackAsync();
            db.ChangeTracker.Clear();
            return new ResultadoReserva(false, "La base rechazó el turno: ya existe uno igual (regla de negocio).", Motivo: "regla");
        }
        turno.Profesional = slot.Profesional;
        return new ResultadoReserva(true, $"Turno {turno.Codigo} reservado.", turno);
    }

    public static async Task<ResultadoReserva> Cancelar(Db db, Sesion s, HashSet<string> permisos, int turnoId, string? correlacion = null)
    {
        var t = await db.Turnos.Include(x => x.Slot).FirstOrDefaultAsync(x => x.Id == turnoId);
        if (t == null || t.Estado is not (EstadoTurno.Confirmado or EstadoTurno.AReprogramar)) return new ResultadoReserva(false, "No existe ese turno activo.");
        if (!Permisos.SobreTurnos(permisos, s, t.PacienteId, db))
        {
            Auditar.Registrar(db, s, "cancelar_turno", t.Codigo, "denegado", null, correlacion);
            await db.SaveChangesAsync();
            return new ResultadoReserva(false, "No tenés permiso para cancelar ese turno.", Motivo: "autorizacion");
        }
        t.Estado = EstadoTurno.Cancelado;
        if (t.Slot is { Estado: EstadoSlot.Reservado }) t.Slot.Estado = EstadoSlot.Libre;
        Auditar.Registrar(db, s, "cancelar_turno", t.Codigo, "ok", null, correlacion);
        await db.SaveChangesAsync();
        return new ResultadoReserva(true, $"Turno {t.Codigo} cancelado.", t);
    }

    static async Task<string> NuevoCodigo(Db db)
    {
        var ultimo = await db.Turnos.OrderByDescending(t => t.Id).Select(t => t.Codigo).FirstOrDefaultAsync();
        var n = ultimo != null && int.TryParse(ultimo[2..], out var x) ? x + 1 : 4001;
        return $"T-{n}";
    }
}
