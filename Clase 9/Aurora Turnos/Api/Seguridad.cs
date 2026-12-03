using System.Security.Claims;
using Aurora.Datos;

namespace Aurora.Api;

/// <summary>Quién hace el pedido. Sale de la cookie firmada, nunca del cuerpo del pedido.</summary>
public sealed record Sesion(int UsuarioId, string Nombre, string Rol, int? PacienteId, int? ProfesionalId)
{
    public static Sesion? De(ClaimsPrincipal u)
    {
        if (u.Identity?.IsAuthenticated != true) return null;
        int? N(string t) => int.TryParse(u.FindFirstValue(t), out var v) ? v : null;
        return new Sesion(N(ClaimTypes.NameIdentifier) ?? 0, u.FindFirstValue(ClaimTypes.Name) ?? "", u.FindFirstValue(ClaimTypes.Role) ?? "",
            N("paciente"), N("profesional"));
    }

    /// <summary>La identidad del agente cuando actúa en nombre de un usuario: guarda quién es el usuario de verdad.</summary>
    public static Sesion Agente(Sesion enNombreDe) => enNombreDe with { Nombre = $"agente-turnos (por {enNombreDe.Nombre})" };
}

/// <summary>
/// Permisos por rol y los de la cuenta de servicio del agente. Cuando el agente actúa en nombre de alguien,
/// el permiso efectivo es la intersección: el agente nunca puede más que la persona, ni la persona más que el agente.
/// </summary>
public static class Permisos
{
    public static readonly Dictionary<string, string[]> PorRol = new()
    {
        [Roles.Paciente] = ["turnos:propios", "ordenes:propias", "resultados:propios", "disponibilidad:ver"],
        [Roles.Recepcion] = ["turnos:todos", "ordenes:todas", "pacientes:ver", "mensajes:aprobar", "disponibilidad:ver"],
        [Roles.Medico] = ["turnos:a_cargo", "resultados:cargar", "agenda:propia", "disponibilidad:ver"],
        [Roles.Admin] = ["auditoria:ver", "guardrails:ver", "agente:configurar", "mensajes:ver", "pacientes:ver"],
    };

    /// <summary>La cuenta de servicio del agente: reservar y consultar disponibilidad. No lee resultados ni manda mails a cualquiera.</summary>
    public static readonly string[] Agente = ["disponibilidad:ver", "turnos:propios", "turnos:todos", "ordenes:propias", "ordenes:todas"];

    public static HashSet<string> De(Sesion s) => [.. PorRol.GetValueOrDefault(s.Rol, [])];
    public static HashSet<string> Efectivos(Sesion enNombreDe) => [.. De(enNombreDe).Intersect(Agente)];

    public static bool Tiene(Sesion s, string permiso) => De(s).Contains(permiso);

    /// <summary>¿Puede actuar sobre los turnos de este paciente?</summary>
    public static bool SobreTurnos(HashSet<string> p, Sesion s, int pacienteId, Db db) =>
        p.Contains("turnos:todos") || (p.Contains("turnos:propios") && s.PacienteId == pacienteId) ||
        (p.Contains("turnos:a_cargo") && s.ProfesionalId != null && db.Turnos.Any(t => t.PacienteId == pacienteId && t.ProfesionalId == s.ProfesionalId));
}

public static class Auditar
{
    public static void Registrar(Db db, Sesion s, string accion, string? recurso = null, string resultado = "ok", string? detalle = null,
        string? correlacion = null, bool comoAgente = false)
    {
        db.Auditoria.Add(new Auditoria
        {
            Actor = comoAgente ? "agente-turnos" : s.Nombre, Rol = comoAgente ? "agente" : s.Rol, EnNombreDe = comoAgente ? $"{s.Nombre} ({s.Rol})" : null,
            Accion = accion, Recurso = recurso, Resultado = resultado, Detalle = detalle, Correlacion = correlacion,
        });
    }
}
