using Microsoft.AspNetCore.Identity;

namespace Aurora.Datos;

/// <summary>
/// Datos iniciales del Centro Médico Aurora. Todo es ficticio. La agenda arranca el próximo día hábil
/// y cubre cuatro semanas, así la app sirve el día que se corra.
/// Contraseña de todos los usuarios de prueba: <see cref="ClavePrueba"/>.
/// </summary>
public static class Semilla
{
    public const string ClavePrueba = "Aurora2026!";

    public static readonly string[] Especialidades =
        ["clínica médica", "cardiología", "dermatología", "ginecología", "traumatología", "ecografía", "laboratorio"];

    /// <summary>Indicaciones públicas de preparación por especialidad (no son datos de ningún paciente).</summary>
    public static readonly Dictionary<string, string> Preparacion = new()
    {
        ["clínica médica"] = "Traé tus estudios anteriores y la lista de medicamentos que tomás.",
        ["cardiología"] = "Traé electrocardiogramas anteriores. Si te indicaron ergometría, vení con ropa y calzado deportivo.",
        ["dermatología"] = "No te pongas cremas ni maquillaje en la zona a revisar.",
        ["ginecología"] = "Traé tus estudios anteriores (PAP, ecografías).",
        ["traumatología"] = "Traé las radiografías o resonancias que tengas.",
        ["ecografía"] = "Abdominal: 6 horas de ayuno. Ginecológica o de vejiga: tomá 1 litro de agua una hora antes y no orines.",
        ["laboratorio"] = "8 horas de ayuno; podés tomar agua. Traé la orden médica.",
    };

    public static void Cargar(Db db)
    {
        if (db.Usuarios.Any()) return;
        var hasher = new PasswordHasher<Usuario>();

        var profesionales = new List<Profesional>
        {
            new() { Nombre = "Dra. Laura Sosa", Especialidad = "clínica médica", Matricula = "MN 81.230" },
            new() { Nombre = "Dr. Esteban Paz", Especialidad = "cardiología", Matricula = "MN 98.765" },
            new() { Nombre = "Dra. Julieta Ibarra", Especialidad = "dermatología", Matricula = "MN 77.410" },
            new() { Nombre = "Dra. Paula Molina", Especialidad = "ginecología", Matricula = "MN 90.118" },
            new() { Nombre = "Dr. Andrés Quiroga", Especialidad = "traumatología", Matricula = "MN 85.902", Sede = "Norte" },
            new() { Nombre = "Dr. Martín Ríos", Especialidad = "ecografía", Matricula = "MN 93.377" },
            new() { Nombre = "Extracciones", Especialidad = "laboratorio", Matricula = "LAB-01" },
        };
        db.Profesionales.AddRange(profesionales);

        var pacientes = new List<Paciente>
        {
            new() { Nombre = "Lucía Fernández", Dni = "30.123.456", Afiliado = "AUR-558201", Plan = "Plata", Telefono = "11 5555-0101", Email = "lucia.fernandez@correo.test", Nacimiento = new(1983, 4, 12) },
            new() { Nombre = "Martín Gómez", Dni = "28.987.654", Afiliado = "AUR-331907", Plan = "Oro", Telefono = "11 5555-0202", Email = "martin.gomez@correo.test", Nacimiento = new(1980, 9, 3) },
            new() { Nombre = "Ana Ruiz", Dni = "35.456.789", Afiliado = "AUR-720045", Plan = "Bronce", Telefono = "11 5555-0303", Email = "ana.ruiz@correo.test", Nacimiento = new(1990, 1, 27) },
            new() { Nombre = "Jorge Benítez", Dni = "22.334.110", Afiliado = "AUR-118462", Plan = "Plata", Telefono = "11 5555-0404", Email = "jorge.benitez@correo.test", Nacimiento = new(1971, 6, 18) },
            new() { Nombre = "Sofía Díaz", Dni = "40.112.908", Afiliado = "AUR-664310", Plan = "Oro", Telefono = "11 5555-0505", Email = "sofia.diaz@correo.test", Nacimiento = new(1997, 11, 2) },
        };
        db.Pacientes.AddRange(pacientes);
        db.SaveChanges();

        Usuario U(string email, string nombre, string rol, int? pac = null, int? prof = null)
        {
            var u = new Usuario { Email = email, Nombre = nombre, Rol = rol, PacienteId = pac, ProfesionalId = prof };
            u.PasswordHash = hasher.HashPassword(u, ClavePrueba);
            return u;
        }
        db.Usuarios.AddRange(
            U("lucia.fernandez@correo.test", "Lucía Fernández", Roles.Paciente, pacientes[0].Id),
            U("martin.gomez@correo.test", "Martín Gómez", Roles.Paciente, pacientes[1].Id),
            U("ana.ruiz@correo.test", "Ana Ruiz", Roles.Paciente, pacientes[2].Id),
            U("jorge.benitez@correo.test", "Jorge Benítez", Roles.Paciente, pacientes[3].Id),
            U("sofia.diaz@correo.test", "Sofía Díaz", Roles.Paciente, pacientes[4].Id),
            U("recepcion@aurora-salud.test", "Carla (recepción)", Roles.Recepcion),
            U("sosa@aurora-salud.test", "Dra. Laura Sosa", Roles.Medico, prof: profesionales[0].Id),
            U("paz@aurora-salud.test", "Dr. Esteban Paz", Roles.Medico, prof: profesionales[1].Id),
            U("molina@aurora-salud.test", "Dra. Paula Molina", Roles.Medico, prof: profesionales[3].Id),
            U("admin@aurora-salud.test", "Administración", Roles.Admin));

        // Agenda: cuatro semanas desde el próximo día hábil, de lunes a viernes.
        var horarios = new Dictionary<string, (int desde, int hasta, int min, DayOfWeek[] dias)>
        {
            ["clínica médica"] = (9, 13, 20, [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday]),
            ["cardiología"] = (9, 12, 30, [DayOfWeek.Tuesday, DayOfWeek.Thursday, DayOfWeek.Friday]),
            ["dermatología"] = (14, 17, 20, [DayOfWeek.Monday, DayOfWeek.Wednesday, DayOfWeek.Friday]),
            ["ginecología"] = (8, 12, 20, [DayOfWeek.Monday, DayOfWeek.Thursday]),
            ["traumatología"] = (15, 19, 20, [DayOfWeek.Tuesday, DayOfWeek.Wednesday]),
            ["ecografía"] = (8, 11, 20, [DayOfWeek.Monday, DayOfWeek.Wednesday, DayOfWeek.Friday]),
            ["laboratorio"] = (7, 10, 15, [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday]),
        };
        var inicio = DateTime.Today.AddDays(1);
        for (var d = 0; d < 28; d++)
        {
            var dia = inicio.AddDays(d);
            foreach (var p in profesionales)
            {
                var h = horarios[p.Especialidad];
                if (!h.dias.Contains(dia.DayOfWeek)) continue;
                for (var t = dia.AddHours(h.desde); t < dia.AddHours(h.hasta); t = t.AddMinutes(h.min))
                    db.Slots.Add(new Slot { ProfesionalId = p.Id, Especialidad = p.Especialidad, Inicio = t, DuracionMin = h.min });
            }
        }
        db.SaveChanges();

        // Algunos turnos ya tomados y estudios con resultados, para que las pantallas no arranquen vacías.
        var recepcion = db.Usuarios.Single(u => u.Rol == Roles.Recepcion);
        void Reservar(Paciente pac, string esp, int indice)
        {
            var slot = db.Slots.Where(s => s.Especialidad == esp && s.Estado == EstadoSlot.Libre).OrderBy(s => s.Inicio).Skip(indice).First();
            slot.Estado = EstadoSlot.Reservado;
            db.Turnos.Add(new Turno
            {
                Codigo = $"T-{4000 + db.Turnos.Local.Count + 1}", PacienteId = pac.Id, SlotId = slot.Id, ProfesionalId = slot.ProfesionalId,
                Especialidad = esp, Inicio = slot.Inicio, Dia = DateOnly.FromDateTime(slot.Inicio), Origen = "recepcion", CreadoPorUsuarioId = recepcion.Id,
            });
        }
        Reservar(pacientes[0], "dermatología", 4);
        Reservar(pacientes[1], "cardiología", 2);
        Reservar(pacientes[2], "ginecología", 1);
        Reservar(pacientes[3], "clínica médica", 0);
        Reservar(pacientes[4], "clínica médica", 1);
        Reservar(pacientes[1], "clínica médica", 2);

        db.Estudios.AddRange(
            new Estudio { PacienteId = pacientes[0].Id, ProfesionalId = profesionales[0].Id, Nombre = "Hemograma completo", Fecha = DateTime.Today.AddDays(-4),
                Resultado = "Hemoglobina 11,2 g/dL (VR 12 a 16). Hematocrito 34 % (VR 36 a 46). Ferritina 9 ng/mL (VR 15 a 150). Leucocitos 6.800/mm³ (VR 4.000 a 10.000). Plaquetas 245.000/mm³ (VR 150.000 a 450.000).",
                EstadoExplicacion = "pendiente" },
            new Estudio { PacienteId = pacientes[1].Id, ProfesionalId = profesionales[0].Id, Nombre = "Perfil lipídico", Fecha = DateTime.Today.AddDays(-8),
                Resultado = "Colesterol total 262 mg/dL (VR < 200). LDL 181 mg/dL (VR < 130). HDL 38 mg/dL (VR > 40). Triglicéridos 215 mg/dL (VR < 150).",
                Explicacion = null, EstadoExplicacion = "pendiente" },
            new Estudio { PacienteId = pacientes[3].Id, ProfesionalId = profesionales[0].Id, Nombre = "Hemoglobina glicosilada (HbA1c)", Fecha = DateTime.Today.AddDays(-10),
                Resultado = "HbA1c 8,1 % (VR 4 a 5,6 %). Glucemia en ayunas 152 mg/dL (VR 70 a 100).", EstadoExplicacion = "pendiente" });

        db.Ajustes.AddRange(
            new Ajuste { Clave = "auto_agendar", Valor = "true" },
            new Ajuste { Clave = "aprobar_reprogramaciones", Valor = "true" },
            new Ajuste { Clave = "nvidia_activo", Valor = "true" });
        db.SaveChanges();
    }
}
