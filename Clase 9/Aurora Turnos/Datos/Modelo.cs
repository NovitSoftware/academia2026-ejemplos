using Microsoft.EntityFrameworkCore;

namespace Aurora.Datos;

public static class Roles
{
    public const string Paciente = "paciente", Recepcion = "recepcion", Medico = "medico", Admin = "admin";
}

public sealed class Usuario
{
    public int Id { get; set; }
    public required string Email { get; set; }
    public required string Nombre { get; set; }
    public required string Rol { get; set; }
    public string PasswordHash { get; set; } = "";
    public int? PacienteId { get; set; }
    public int? ProfesionalId { get; set; }
    public bool Activo { get; set; } = true;
}

public sealed class Paciente
{
    public int Id { get; set; }
    public required string Nombre { get; set; }
    public required string Dni { get; set; }
    public required string Afiliado { get; set; }
    public required string Plan { get; set; }
    public required string Telefono { get; set; }
    public required string Email { get; set; }
    public DateOnly Nacimiento { get; set; }
}

public sealed class Profesional
{
    public int Id { get; set; }
    public required string Nombre { get; set; }
    public required string Especialidad { get; set; }
    public required string Matricula { get; set; }
    public string Sede { get; set; } = "Centro";
}

public static class EstadoSlot { public const string Libre = "libre", Reservado = "reservado", Bloqueado = "bloqueado"; }

/// <summary>Un horario de la agenda de un profesional.</summary>
public sealed class Slot
{
    public int Id { get; set; }
    public int ProfesionalId { get; set; }
    public Profesional? Profesional { get; set; }
    public required string Especialidad { get; set; }
    public DateTime Inicio { get; set; }
    public int DuracionMin { get; set; } = 20;
    public string Estado { get; set; } = EstadoSlot.Libre;
}

public static class EstadoTurno
{
    public const string Confirmado = "confirmado", Cancelado = "cancelado", AReprogramar = "a_reprogramar", Atendido = "atendido";
}

public sealed class Turno
{
    public int Id { get; set; }
    public required string Codigo { get; set; }
    public int PacienteId { get; set; }
    public Paciente? Paciente { get; set; }
    public int SlotId { get; set; }
    public Slot? Slot { get; set; }
    public int ProfesionalId { get; set; }
    public Profesional? Profesional { get; set; }
    public required string Especialidad { get; set; }
    public DateTime Inicio { get; set; }
    /// <summary>El día del turno: la regla "un turno por paciente, especialidad y día" es un índice único sobre esto.</summary>
    public DateOnly Dia { get; set; }
    public string Estado { get; set; } = EstadoTurno.Confirmado;
    /// <summary>paciente, recepcion, agente, reprogramacion.</summary>
    public string Origen { get; set; } = "paciente";
    public int? OrdenId { get; set; }
    public int CreadoPorUsuarioId { get; set; }
    public DateTime Creado { get; set; } = DateTime.Now;
    public bool RecordatorioEnviado { get; set; }
    /// <summary>JSON con los horarios que propuso el agente cuando hay que reprogramar.</summary>
    public string? Propuestas { get; set; }
    public string? MensajeReprogramacion { get; set; }
}

public static class EstadoOrden
{
    public const string Recibida = "recibida", Procesando = "procesando", Propuesta = "propuesta", Agendada = "agendada",
        Revisar = "revisar", Rechazada = "rechazada", Error = "error";
}

public sealed class Orden
{
    public int Id { get; set; }
    public int PacienteId { get; set; }
    public Paciente? Paciente { get; set; }
    public int SubidaPorUsuarioId { get; set; }
    public required string Archivo { get; set; }
    public required string NombreOriginal { get; set; }
    public required string TipoContenido { get; set; }
    public string? TextoExtraido { get; set; }
    public string Estado { get; set; } = EstadoOrden.Recibida;
    /// <summary>JSON con lo que extrajo el agente: especialidad, estudio, médico, fecha, paciente, confianza.</summary>
    public string? Extraccion { get; set; }
    /// <summary>JSON con los horarios propuestos.</summary>
    public string? Propuestas { get; set; }
    public bool Injection { get; set; }
    public string? Motivo { get; set; }
    public int? TurnoId { get; set; }
    public DateTime Creada { get; set; } = DateTime.Now;
    public DateTime? Procesada { get; set; }
}

public sealed class Estudio
{
    public int Id { get; set; }
    public int PacienteId { get; set; }
    public Paciente? Paciente { get; set; }
    public int ProfesionalId { get; set; }
    public Profesional? Profesional { get; set; }
    public required string Nombre { get; set; }
    public DateTime Fecha { get; set; } = DateTime.Now;
    public required string Resultado { get; set; }
    public string? Archivo { get; set; }
    public string? Explicacion { get; set; }
    /// <summary>pendiente, lista, error.</summary>
    public string EstadoExplicacion { get; set; } = "pendiente";
}

public sealed class Notificacion
{
    public int Id { get; set; }
    public int UsuarioId { get; set; }
    public required string Texto { get; set; }
    public string? Enlace { get; set; }
    public DateTime Creada { get; set; } = DateTime.Now;
    public bool Leida { get; set; }
}

public static class EstadoMensaje
{
    public const string PendienteAprobacion = "pendiente_aprobacion", Pendiente = "pendiente", Enviado = "enviado", Error = "error", Rechazado = "rechazado";
}

/// <summary>Outbox: el mail se guarda en la misma transacción que el cambio que lo origina y lo manda otro proceso.</summary>
public sealed class Mensaje
{
    public int Id { get; set; }
    public required string Para { get; set; }
    public required string Asunto { get; set; }
    public required string Cuerpo { get; set; }
    public string Estado { get; set; } = EstadoMensaje.Pendiente;
    /// <summary>Única: el mismo recordatorio no se encola dos veces.</summary>
    public required string Clave { get; set; }
    public string Origen { get; set; } = "sistema";
    public bool GeneradoPorIa { get; set; }
    public int Intentos { get; set; }
    public DateTime ProximoIntento { get; set; } = DateTime.Now;
    public string? Error { get; set; }
    public DateTime Creado { get; set; } = DateTime.Now;
    public DateTime? Enviado { get; set; }
    public string? AprobadoPor { get; set; }
}

public sealed class ClaveIdempotencia
{
    public required string Clave { get; set; }
    public required string Resultado { get; set; }
    public DateTime Creada { get; set; } = DateTime.Now;
}

public sealed class Auditoria
{
    public long Id { get; set; }
    public DateTime Fecha { get; set; } = DateTime.Now;
    public required string Actor { get; set; }
    public required string Rol { get; set; }
    /// <summary>Si actuó el agente, en nombre de quién (identidad efectiva).</summary>
    public string? EnNombreDe { get; set; }
    public required string Accion { get; set; }
    public string? Recurso { get; set; }
    /// <summary>ok, denegado, error.</summary>
    public string Resultado { get; set; } = "ok";
    public string? Detalle { get; set; }
    public string? Correlacion { get; set; }
}

public sealed class EventoGuardrail
{
    public long Id { get; set; }
    public DateTime Fecha { get; set; } = DateTime.Now;
    /// <summary>injection, dlp_bloqueo, autorizacion_denegada, identidad, fallback, breaker.</summary>
    public required string Tipo { get; set; }
    public string Severidad { get; set; } = "media";
    public required string Detalle { get; set; }
    public int? OrdenId { get; set; }
    public string? Correlacion { get; set; }
}

public static class EstadoTrabajo { public const string Pendiente = "pendiente", Corriendo = "corriendo", Ok = "ok", Error = "error"; }

/// <summary>La cola de trabajos del agente.</summary>
public sealed class Trabajo
{
    public long Id { get; set; }
    /// <summary>procesar_orden, explicar_resultado, recordatorio, reprogramar.</summary>
    public required string Tipo { get; set; }
    public int RecursoId { get; set; }
    public string Estado { get; set; } = EstadoTrabajo.Pendiente;
    public int Intentos { get; set; }
    public DateTime ProximoIntento { get; set; } = DateTime.Now;
    public DateTime Creado { get; set; } = DateTime.Now;
    public DateTime? Terminado { get; set; }
    public string? Resultado { get; set; }
    public string? Error { get; set; }
    public required string Correlacion { get; set; }
    /// <summary>Única cuando no es null: el mismo trabajo no se encola dos veces.</summary>
    public string? Clave { get; set; }
}

/// <summary>Cada llamada a un modelo: qué proveedor, si salió de la red, cuánto tardó y cuántos tokens.</summary>
public sealed class LlamadaModelo
{
    public long Id { get; set; }
    public DateTime Fecha { get; set; } = DateTime.Now;
    public long? TrabajoId { get; set; }
    public required string Tarea { get; set; }
    public required string Proveedor { get; set; }
    public required string Modelo { get; set; }
    public string? Respondio { get; set; }
    public bool SalioDeLaRed { get; set; }
    public long Ms { get; set; }
    public long TokensEntrada { get; set; }
    public long TokensSalida { get; set; }
    /// <summary>ok, error, bloqueado_dlp, breaker_abierto, fallback.</summary>
    public required string Estado { get; set; }
    public string? Detalle { get; set; }
    public string? Correlacion { get; set; }
}

public sealed class Ajuste
{
    public required string Clave { get; set; }
    public required string Valor { get; set; }
}

public sealed class Db(DbContextOptions<Db> o) : DbContext(o)
{
    public DbSet<Usuario> Usuarios => Set<Usuario>();
    public DbSet<Paciente> Pacientes => Set<Paciente>();
    public DbSet<Profesional> Profesionales => Set<Profesional>();
    public DbSet<Slot> Slots => Set<Slot>();
    public DbSet<Turno> Turnos => Set<Turno>();
    public DbSet<Orden> Ordenes => Set<Orden>();
    public DbSet<Estudio> Estudios => Set<Estudio>();
    public DbSet<Notificacion> Notificaciones => Set<Notificacion>();
    public DbSet<Mensaje> Mensajes => Set<Mensaje>();
    public DbSet<ClaveIdempotencia> Claves => Set<ClaveIdempotencia>();
    public DbSet<Auditoria> Auditoria => Set<Auditoria>();
    public DbSet<EventoGuardrail> Guardrails => Set<EventoGuardrail>();
    public DbSet<Trabajo> Trabajos => Set<Trabajo>();
    public DbSet<LlamadaModelo> Llamadas => Set<LlamadaModelo>();
    public DbSet<Ajuste> Ajustes => Set<Ajuste>();

    protected override void OnModelCreating(ModelBuilder m)
    {
        m.Entity<Usuario>().HasIndex(u => u.Email).IsUnique();
        m.Entity<Paciente>().HasIndex(p => p.Dni).IsUnique();
        m.Entity<Slot>().HasIndex(s => new { s.Especialidad, s.Inicio });
        m.Entity<Turno>().HasIndex(t => t.Codigo).IsUnique();
        // La regla de negocio contra duplicados vive en la base: un turno activo por paciente, especialidad y día.
        m.Entity<Turno>().HasIndex(t => new { t.PacienteId, t.Especialidad, t.Dia }).IsUnique().HasFilter("Estado = 'confirmado'");
        // Un slot no puede tener dos turnos confirmados.
        m.Entity<Turno>().HasIndex(t => t.SlotId).IsUnique().HasFilter("Estado = 'confirmado'");
        m.Entity<Mensaje>().HasIndex(x => x.Clave).IsUnique();
        m.Entity<ClaveIdempotencia>().HasKey(c => c.Clave);
        m.Entity<Trabajo>().HasIndex(t => t.Clave).IsUnique().HasFilter("Clave IS NOT NULL");
        m.Entity<Trabajo>().HasIndex(t => new { t.Estado, t.ProximoIntento });
        m.Entity<Ajuste>().HasKey(a => a.Clave);
    }
}
