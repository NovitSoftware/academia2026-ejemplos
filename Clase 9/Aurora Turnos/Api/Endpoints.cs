using System.Globalization;
using System.Security.Claims;
using System.Text;
using Aurora.Agente;
using Aurora.Datos;
using MesaYa.Comun;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using UglyToad.PdfPig;

namespace Aurora.Api;

public static class Endpoints
{
    static readonly CultureInfo Ar = CultureInfo.GetCultureInfo("es-AR");

    static Dict T(Turno t) => new()
    {
        ["id"] = (long)t.Id, ["codigo"] = t.Codigo, ["paciente_id"] = (long)t.PacienteId, ["paciente"] = t.Paciente?.Nombre, ["especialidad"] = t.Especialidad,
        ["inicio"] = t.Inicio.ToString("s"), ["profesional"] = t.Profesional?.Nombre, ["sede"] = t.Profesional?.Sede, ["estado"] = t.Estado, ["origen"] = t.Origen,
        ["recordatorio"] = t.RecordatorioEnviado, ["propuestas"] = t.Propuestas == null ? null : J.Leer(t.Propuestas), ["mensaje_reprogramacion"] = t.MensajeReprogramacion,
    };

    static Dict O(Orden o) => new()
    {
        ["id"] = (long)o.Id, ["paciente_id"] = (long)o.PacienteId, ["paciente"] = o.Paciente?.Nombre, ["archivo"] = o.NombreOriginal, ["tipo"] = o.TipoContenido,
        ["estado"] = o.Estado, ["texto"] = o.TextoExtraido, ["extraccion"] = o.Extraccion == null ? null : J.Leer(o.Extraccion),
        ["propuestas"] = o.Propuestas == null ? null : J.Leer(o.Propuestas), ["injection"] = o.Injection, ["motivo"] = o.Motivo,
        ["turno_id"] = o.TurnoId, ["creada"] = o.Creada.ToString("s"), ["procesada"] = o.Procesada?.ToString("s"),
    };

    static IResult Prohibido(Db db, Sesion s, string accion, string? recurso = null)
    {
        Auditar.Registrar(db, s, accion, recurso, "denegado");
        db.SaveChanges();
        return Http.Error(403, "No tenés permiso para esto.");
    }

    static Sesion S(HttpContext c) => Sesion.De(c.User) ?? throw new ErrorHttp(401, "Ingresá primero.");

    public static void Mapear(WebApplication app)
    {
        var api = app.MapGroup("/api");
        var conSesion = api.MapGroup("").RequireAuthorization();

        // ---------- ingreso ----------
        api.MapPost("/ingresar", async (HttpContext c, Db db) =>
        {
            var p = await Http.Cuerpo(c.Request);
            var u = await db.Usuarios.FirstOrDefaultAsync(x => x.Email == p.Str("email").Trim().ToLower() && x.Activo);
            if (u == null || new PasswordHasher<Usuario>().VerifyHashedPassword(u, u.PasswordHash, p.Str("clave")) == PasswordVerificationResult.Failed)
            {
                db.Auditoria.Add(new Auditoria { Actor = p.Str("email"), Rol = "anónimo", Accion = "ingresar", Resultado = "denegado" });
                await db.SaveChangesAsync();
                return Http.Error(401, "Mail o contraseña incorrectos.");
            }
            var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, u.Id.ToString()), new(ClaimTypes.Name, u.Nombre), new(ClaimTypes.Role, u.Rol) };
            if (u.PacienteId != null) claims.Add(new("paciente", u.PacienteId.ToString()!));
            if (u.ProfesionalId != null) claims.Add(new("profesional", u.ProfesionalId.ToString()!));
            await c.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme)));
            db.Auditoria.Add(new Auditoria { Actor = u.Nombre, Rol = u.Rol, Accion = "ingresar" });
            await db.SaveChangesAsync();
            return Http.Json(new Dict { ["nombre"] = u.Nombre, ["rol"] = u.Rol });
        });

        api.MapPost("/registro", async (HttpContext c, Db db) =>
        {
            var p = await Http.Cuerpo(c.Request);
            var email = p.Str("email").Trim().ToLower();
            if (p.Str("nombre").Trim().Length < 5 || !email.Contains('@') || p.Str("dni").Trim().Length < 7 || p.Str("clave").Length < 8)
                return Http.Error(400, "Completá nombre y apellido, DNI, mail y una contraseña de al menos 8 caracteres.");
            if (await db.Usuarios.AnyAsync(u => u.Email == email) || await db.Pacientes.AnyAsync(x => x.Dni == p.Str("dni").Trim()))
                return Http.Error(409, "Ya existe una cuenta con ese mail o DNI.");
            var pac = new Paciente
            {
                Nombre = p.Str("nombre").Trim(), Dni = p.Str("dni").Trim(), Email = email, Telefono = p.Str("telefono").Trim(), Plan = p.Str("plan", "Bronce"),
                Afiliado = $"AUR-{Random.Shared.Next(100000, 999999)}",
            };
            db.Pacientes.Add(pac);
            await db.SaveChangesAsync();
            var u = new Usuario { Email = email, Nombre = pac.Nombre, Rol = Roles.Paciente, PacienteId = pac.Id };
            u.PasswordHash = new PasswordHasher<Usuario>().HashPassword(u, p.Str("clave"));
            db.Usuarios.Add(u);
            db.Auditoria.Add(new Auditoria { Actor = u.Nombre, Rol = u.Rol, Accion = "registro" });
            await db.SaveChangesAsync();
            return Http.Json(new Dict { ["ok"] = true });
        });

        api.MapPost("/salir", async (HttpContext c) => { await c.SignOutAsync(); return Http.Json(new Dict()); });

        conSesion.MapGet("/yo", async (HttpContext c, Db db) =>
        {
            var s = S(c);
            var pendientes = await db.Notificaciones.CountAsync(n => n.UsuarioId == s.UsuarioId && !n.Leida);
            return Http.Json(new Dict
            {
                ["id"] = (long)s.UsuarioId, ["nombre"] = s.Nombre, ["rol"] = s.Rol, ["paciente_id"] = s.PacienteId, ["profesional_id"] = s.ProfesionalId,
                ["permisos"] = Permisos.De(s).Order().ToList(), ["notificaciones"] = (long)pendientes,
            });
        });

        // ---------- comunes ----------
        conSesion.MapGet("/especialidades", (Db db) => Http.Json(new Dict
        {
            ["especialidades"] = Semilla.Especialidades.ToList(),
            ["profesionales"] = db.Profesionales.OrderBy(p => p.Especialidad).AsEnumerable().Select(p => new Dict { ["id"] = (long)p.Id, ["nombre"] = p.Nombre, ["especialidad"] = p.Especialidad, ["sede"] = p.Sede }).ToList(),
            ["preparacion"] = Semilla.Preparacion,
        }));

        conSesion.MapGet("/disponibilidad", (HttpContext c, Db db, string especialidad, string? desde, int? dias, int? profesional) =>
        {
            var d = DateTime.TryParse(desde, out var x) ? x.Date : DateTime.Today;
            if (d < DateTime.Now) d = DateTime.Now;
            var libres = AgendaServicio.Libres(db, especialidad, d, d.Date.AddDays(dias ?? 7), profesional).Take(200).ToList();
            return Http.Json(libres.Select(s => new Dict { ["id"] = (long)s.Id, ["inicio"] = s.Inicio.ToString("s"), ["profesional"] = s.Profesional!.Nombre, ["profesional_id"] = (long)s.ProfesionalId, ["sede"] = s.Profesional.Sede }).ToList());
        });

        conSesion.MapGet("/notificaciones", async (HttpContext c, Db db) =>
        {
            var s = S(c);
            var l = await db.Notificaciones.Where(n => n.UsuarioId == s.UsuarioId).OrderByDescending(n => n.Id).Take(30).ToListAsync();
            return Http.Json(l.Select(n => new Dict { ["id"] = (long)n.Id, ["texto"] = n.Texto, ["enlace"] = n.Enlace, ["creada"] = n.Creada.ToString("s"), ["leida"] = n.Leida }).ToList());
        });
        conSesion.MapPost("/notificaciones/leidas", async (HttpContext c, Db db) =>
        {
            var s = S(c);
            await db.Notificaciones.Where(n => n.UsuarioId == s.UsuarioId && !n.Leida).ExecuteUpdateAsync(u => u.SetProperty(n => n.Leida, true));
            return Http.Json(new Dict());
        });

        // ---------- turnos ----------
        conSesion.MapGet("/mis/turnos", async (HttpContext c, Db db) =>
        {
            var s = S(c);
            if (s.PacienteId == null) return Http.Error(403, "Solo para pacientes.");
            var l = await db.Turnos.Include(t => t.Profesional).Where(t => t.PacienteId == s.PacienteId && t.Estado != EstadoTurno.Cancelado && t.Inicio > DateTime.Today.AddDays(-30))
                .OrderBy(t => t.Inicio).ToListAsync();
            return Http.Json(l.Select(T).ToList());
        });

        conSesion.MapPost("/turnos", async (HttpContext c, Db db) =>
        {
            var s = S(c);
            var p = await Http.Cuerpo(c.Request);
            var paciente = s.Rol == Roles.Paciente ? s.PacienteId!.Value : p.I("paciente_id");
            var r = await AgendaServicio.Reservar(db, s, Permisos.De(s), paciente, p.I("slot_id"), s.Rol == Roles.Paciente ? "paciente" : "recepcion");
            return r.Ok ? Http.Json(T(r.Turno!)) : Http.Error(r.Motivo == "autorizacion" ? 403 : 409, r.Mensaje);
        });

        conSesion.MapDelete("/turnos/{id:int}", async (HttpContext c, Db db, int id) =>
        {
            var s = S(c);
            var r = await AgendaServicio.Cancelar(db, s, Permisos.De(s), id);
            return r.Ok ? Http.Json(new Dict { ["ok"] = true }) : Http.Error(r.Motivo == "autorizacion" ? 403 : 404, r.Mensaje);
        });

        // El paciente elige una de las opciones de reprogramación.
        conSesion.MapPost("/turnos/{id:int}/elegir", async (HttpContext c, Db db, int id) =>
        {
            var s = S(c);
            var p = await Http.Cuerpo(c.Request);
            var t = await db.Turnos.FirstOrDefaultAsync(x => x.Id == id && x.Estado == EstadoTurno.AReprogramar);
            if (t == null) return Http.Error(404, "Ese turno no está para reprogramar.");
            var opciones = t.Propuestas == null ? [] : J.Leer(t.Propuestas) as List<object?> ?? [];
            if (!opciones.OfType<Dict>().Any(o => o.I("slot_id") == p.I("slot_id"))) return Http.Error(400, "Elegí una de las opciones propuestas.");
            var r = await AgendaServicio.Reservar(db, s, Permisos.De(s), t.PacienteId, p.I("slot_id"), "reprogramacion", claveIdem: $"reprogramar:{t.Id}:elegido");
            if (!r.Ok) return Http.Error(r.Motivo == "autorizacion" ? 403 : 409, r.Mensaje);
            t.Estado = EstadoTurno.Cancelado;
            await db.SaveChangesAsync();
            return Http.Json(T(r.Turno!));
        });

        // ---------- órdenes ----------
        conSesion.MapPost("/ordenes", async (HttpContext c, Db db, IConfiguration config) =>
        {
            var s = S(c);
            var form = await c.Request.ReadFormAsync();
            var archivo = form.Files.FirstOrDefault();
            if (archivo == null || archivo.Length == 0) return Http.Error(400, "Adjuntá la orden (PDF, foto o texto).");
            if (archivo.Length > 8_000_000) return Http.Error(400, "El archivo es demasiado grande (máximo 8 MB).");
            var tipo = archivo.ContentType switch
            {
                "application/pdf" or "image/png" or "image/jpeg" or "image/webp" or "text/plain" => archivo.ContentType,
                _ => null,
            };
            if (tipo == null) return Http.Error(400, "Formatos aceptados: PDF, PNG, JPG, WEBP o TXT.");
            var paciente = s.Rol == Roles.Paciente ? s.PacienteId!.Value : int.TryParse(form["paciente_id"], out var pid) ? pid : 0;
            if (!Permisos.SobreTurnos(Permisos.De(s), s, paciente, db)) return Prohibido(db, s, "subir_orden", $"paciente {paciente}");
            var carpeta = Path.GetFullPath(config["Archivos"] ?? "datos/archivos");
            Directory.CreateDirectory(carpeta);
            var nombre = $"{Guid.NewGuid():N}{Path.GetExtension(archivo.FileName).ToLowerInvariant()}";
            await using (var f = File.Create(Path.Combine(carpeta, nombre))) await archivo.CopyToAsync(f);
            var o = new Orden { PacienteId = paciente, SubidaPorUsuarioId = s.UsuarioId, Archivo = nombre, NombreOriginal = Path.GetFileName(archivo.FileName), TipoContenido = tipo };
            db.Ordenes.Add(o);
            Auditar.Registrar(db, s, "subir_orden", o.NombreOriginal);
            await db.SaveChangesAsync();
            await Cola.Encolar(db, "procesar_orden", o.Id, $"orden:{o.Id}");
            return Http.Json(O(o));
        }).DisableAntiforgery();

        conSesion.MapGet("/mis/ordenes", async (HttpContext c, Db db) =>
        {
            var s = S(c);
            if (s.PacienteId == null) return Http.Error(403, "Solo para pacientes.");
            var l = await db.Ordenes.Where(o => o.PacienteId == s.PacienteId).OrderByDescending(o => o.Id).ToListAsync();
            // El paciente no ve el texto crudo ni las alertas internas.
            return Http.Json(l.Select(o => O(o).Con(new Dict { ["texto"] = null, ["injection"] = null })).ToList());
        });

        conSesion.MapGet("/ordenes/{id:int}/archivo", async (HttpContext c, Db db, IConfiguration config, int id) =>
        {
            var s = S(c);
            var o = await db.Ordenes.FindAsync(id);
            if (o == null) return Http.Error(404, "No existe.");
            if (!(Permisos.Tiene(s, "ordenes:todas") || (Permisos.Tiene(s, "ordenes:propias") && s.PacienteId == o.PacienteId))) return Prohibido(db, s, "ver_orden", $"orden {id}");
            return Results.File(Path.Combine(Path.GetFullPath(config["Archivos"] ?? "datos/archivos"), o.Archivo), o.TipoContenido);
        });

        conSesion.MapPost("/ordenes/{id:int}/elegir", async (HttpContext c, Db db, int id) =>
        {
            var s = S(c);
            var p = await Http.Cuerpo(c.Request);
            var o = await db.Ordenes.FindAsync(id);
            if (o == null || o.Estado != EstadoOrden.Propuesta) return Http.Error(404, "Esa orden no tiene horarios propuestos.");
            var opciones = o.Propuestas == null ? [] : J.Leer(o.Propuestas) as List<object?> ?? [];
            if (!opciones.OfType<Dict>().Any(x => x.I("slot_id") == p.I("slot_id"))) return Http.Error(400, "Elegí uno de los horarios propuestos.");
            var r = await AgendaServicio.Reservar(db, s, Permisos.De(s), o.PacienteId, p.I("slot_id"), "paciente", claveIdem: $"orden:{o.Id}:reserva", ordenId: o.Id);
            if (!r.Ok) return Http.Error(r.Motivo == "autorizacion" ? 403 : 409, r.Mensaje);
            o.TurnoId = r.Turno!.Id;
            o.Estado = EstadoOrden.Agendada;
            o.Motivo = $"El paciente eligió {r.Turno.Codigo}.";
            await db.SaveChangesAsync();
            return Http.Json(O(o));
        });

        conSesion.MapGet("/ordenes", async (HttpContext c, Db db, string? estado) =>
        {
            var s = S(c);
            if (!Permisos.Tiene(s, "ordenes:todas")) return Prohibido(db, s, "listar_ordenes");
            var q = db.Ordenes.Include(o => o.Paciente).AsQueryable();
            if (!string.IsNullOrEmpty(estado)) q = q.Where(o => o.Estado == estado);
            return Http.Json((await q.OrderByDescending(o => o.Id).Take(100).ToListAsync()).Select(O).ToList());
        });

        // Recepción resuelve una orden que quedó en revisión: agendar en un horario, o rechazarla.
        conSesion.MapPost("/ordenes/{id:int}/resolver", async (HttpContext c, Db db, int id) =>
        {
            var s = S(c);
            if (!Permisos.Tiene(s, "ordenes:todas")) return Prohibido(db, s, "resolver_orden", $"orden {id}");
            var p = await Http.Cuerpo(c.Request);
            var o = await db.Ordenes.Include(x => x.Paciente).FirstOrDefaultAsync(x => x.Id == id);
            if (o == null) return Http.Error(404, "No existe.");
            if (p.Str("accion") == "rechazar")
            {
                o.Estado = EstadoOrden.Rechazada;
                o.Motivo = "Rechazada por recepción: " + p.Str("motivo", "sin motivo");
                Auditar.Registrar(db, s, "rechazar_orden", $"orden {id}", "ok", p.Str("motivo"));
                var u = await db.Usuarios.FirstOrDefaultAsync(x => x.Id == o.SubidaPorUsuarioId);
                if (u != null) db.Notificaciones.Add(new Notificacion { UsuarioId = u.Id, Texto = $"Tu orden no se pudo agendar: {p.Str("motivo", "comunicate con recepción")}.", Enlace = "#/ordenes" });
                await db.SaveChangesAsync();
                return Http.Json(O(o));
            }
            var r = await AgendaServicio.Reservar(db, s, Permisos.De(s), o.PacienteId, p.I("slot_id"), "recepcion", claveIdem: $"orden:{o.Id}:reserva", ordenId: o.Id);
            if (!r.Ok) return Http.Error(409, r.Mensaje);
            o.TurnoId = r.Turno!.Id;
            o.Estado = EstadoOrden.Agendada;
            o.Motivo = $"Agendada por recepción: {r.Turno.Codigo}.";
            var up = await db.Usuarios.FirstOrDefaultAsync(x => x.Id == o.SubidaPorUsuarioId);
            if (up != null) db.Notificaciones.Add(new Notificacion { UsuarioId = up.Id, Texto = $"Tu orden ya tiene turno: {r.Turno.Codigo} el {r.Turno.Inicio:dd/MM HH:mm}.", Enlace = "#/turnos" });
            await db.SaveChangesAsync();
            return Http.Json(O(o));
        });

        conSesion.MapPost("/ordenes/{id:int}/reprocesar", async (HttpContext c, Db db, int id) =>
        {
            var s = S(c);
            if (!Permisos.Tiene(s, "ordenes:todas")) return Prohibido(db, s, "reprocesar_orden", $"orden {id}");
            var o = await db.Ordenes.FindAsync(id);
            if (o == null || o.Estado == EstadoOrden.Agendada) return Http.Error(409, "No se puede reprocesar.");
            o.Estado = EstadoOrden.Recibida;
            Auditar.Registrar(db, s, "reprocesar_orden", $"orden {id}");
            await db.SaveChangesAsync();
            await Cola.Encolar(db, "procesar_orden", o.Id, $"orden:{o.Id}:{DateTime.Now:HHmmss}");
            return Http.Json(O(o));
        });

        // ---------- resultados ----------
        conSesion.MapGet("/mis/resultados", async (HttpContext c, Db db) =>
        {
            var s = S(c);
            if (!Permisos.Tiene(s, "resultados:propios")) return Prohibido(db, s, "ver_resultados");
            var l = await db.Estudios.Include(e => e.Profesional).Where(e => e.PacienteId == s.PacienteId).OrderByDescending(e => e.Fecha).ToListAsync();
            return Http.Json(l.Select(e => new Dict
            {
                ["id"] = (long)e.Id, ["nombre"] = e.Nombre, ["fecha"] = e.Fecha.ToString("s"), ["resultado"] = e.Resultado, ["profesional"] = e.Profesional?.Nombre,
                ["explicacion"] = e.Explicacion, ["estado_explicacion"] = e.EstadoExplicacion,
            }).ToList());
        });

        // ---------- recepción ----------
        conSesion.MapGet("/agenda", async (HttpContext c, Db db, string? desde, int? dias, int? profesional) =>
        {
            var s = S(c);
            if (!Permisos.Tiene(s, "turnos:todos") && !Permisos.Tiene(s, "turnos:a_cargo")) return Prohibido(db, s, "ver_agenda");
            var d = DateTime.TryParse(desde, out var x) ? x.Date : DateTime.Today;
            var q = db.Turnos.Include(t => t.Paciente).Include(t => t.Profesional).Where(t => t.Inicio >= d && t.Inicio < d.AddDays(dias ?? 1) && t.Estado != EstadoTurno.Cancelado);
            if (s.Rol == Roles.Medico) q = q.Where(t => t.ProfesionalId == s.ProfesionalId);
            else if (profesional != null) q = q.Where(t => t.ProfesionalId == profesional);
            return Http.Json((await q.OrderBy(t => t.Inicio).ToListAsync()).Select(T).ToList());
        });

        conSesion.MapGet("/pacientes", async (HttpContext c, Db db, string? q) =>
        {
            var s = S(c);
            if (!Permisos.Tiene(s, "pacientes:ver") && s.Rol != Roles.Medico) return Prohibido(db, s, "buscar_pacientes");
            var l = db.Pacientes.AsQueryable();
            if (s.Rol == Roles.Medico) l = l.Where(p => db.Turnos.Any(t => t.PacienteId == p.Id && t.ProfesionalId == s.ProfesionalId));
            var lista = await l.OrderBy(p => p.Nombre).Take(200).ToListAsync();
            if (!string.IsNullOrWhiteSpace(q)) lista = lista.Where(p => Texto.Plano(p.Nombre + " " + p.Dni + " " + p.Email).Contains(Texto.Plano(q))).ToList();
            return Http.Json(lista.Select(p => new Dict { ["id"] = (long)p.Id, ["nombre"] = p.Nombre, ["dni"] = p.Dni, ["email"] = p.Email, ["telefono"] = p.Telefono, ["plan"] = p.Plan, ["afiliado"] = p.Afiliado }).ToList());
        });

        conSesion.MapGet("/pacientes/{id:int}", async (HttpContext c, Db db, int id) =>
        {
            var s = S(c);
            if (!Permisos.Tiene(s, "pacientes:ver")) return Prohibido(db, s, "ver_paciente", $"paciente {id}");
            var p = await db.Pacientes.FindAsync(id);
            if (p == null) return Http.Error(404, "No existe.");
            var turnos = await db.Turnos.Include(t => t.Profesional).Where(t => t.PacienteId == id).OrderByDescending(t => t.Inicio).Take(30).ToListAsync();
            var ordenes = await db.Ordenes.Where(o => o.PacienteId == id).OrderByDescending(o => o.Id).Take(20).ToListAsync();
            Auditar.Registrar(db, s, "ver_ficha_paciente", p.Nombre);
            await db.SaveChangesAsync();
            // Recepción ve datos de contacto y turnos, no resultados de estudios.
            return Http.Json(new Dict
            {
                ["paciente"] = new Dict { ["id"] = (long)p.Id, ["nombre"] = p.Nombre, ["dni"] = p.Dni, ["email"] = p.Email, ["telefono"] = p.Telefono, ["plan"] = p.Plan, ["afiliado"] = p.Afiliado },
                ["turnos"] = turnos.Select(T).ToList(), ["ordenes"] = ordenes.Select(O).ToList(),
            });
        });

        conSesion.MapGet("/mensajes", async (HttpContext c, Db db, string? estado) =>
        {
            var s = S(c);
            if (!Permisos.Tiene(s, "mensajes:aprobar") && !Permisos.Tiene(s, "mensajes:ver")) return Prohibido(db, s, "ver_mensajes");
            var q = db.Mensajes.AsQueryable();
            if (!string.IsNullOrEmpty(estado)) q = q.Where(m => m.Estado == estado);
            var l = await q.OrderByDescending(m => m.Id).Take(100).ToListAsync();
            return Http.Json(l.Select(m => new Dict
            {
                ["id"] = (long)m.Id, ["para"] = m.Para, ["asunto"] = m.Asunto, ["cuerpo"] = m.Cuerpo, ["estado"] = m.Estado, ["clave"] = m.Clave, ["origen"] = m.Origen,
                ["ia"] = m.GeneradoPorIa, ["intentos"] = (long)m.Intentos, ["error"] = m.Error, ["creado"] = m.Creado.ToString("s"), ["enviado"] = m.Enviado?.ToString("s"), ["aprobado_por"] = m.AprobadoPor,
            }).ToList());
        });

        conSesion.MapPost("/mensajes/{id:int}/aprobar", async (HttpContext c, Db db, int id) =>
        {
            var s = S(c);
            if (!Permisos.Tiene(s, "mensajes:aprobar")) return Prohibido(db, s, "aprobar_mensaje", $"mensaje {id}");
            var p = await Http.Cuerpo(c.Request);
            var m = await db.Mensajes.FindAsync(id);
            if (m == null || m.Estado != EstadoMensaje.PendienteAprobacion) return Http.Error(404, "No hay un mensaje pendiente con ese id.");
            if (p.B("aprobar"))
            {
                if (p.Str("cuerpo").Trim().Length > 0) m.Cuerpo = p.Str("cuerpo").Trim();
                m.Estado = EstadoMensaje.Pendiente;
                m.AprobadoPor = s.Nombre;
            }
            else m.Estado = EstadoMensaje.Rechazado;
            Auditar.Registrar(db, s, p.B("aprobar") ? "aprobar_mensaje" : "rechazar_mensaje", m.Clave);
            await db.SaveChangesAsync();
            return Http.Json(new Dict { ["estado"] = m.Estado });
        });

        // ---------- médico ----------
        conSesion.MapPost("/estudios", async (HttpContext c, Db db) =>
        {
            var s = S(c);
            if (!Permisos.Tiene(s, "resultados:cargar")) return Prohibido(db, s, "cargar_resultado");
            int paciente; string nombre, resultado;
            if (c.Request.HasFormContentType)
            {
                var form = await c.Request.ReadFormAsync();
                paciente = int.TryParse(form["paciente_id"], out var x) ? x : 0;
                nombre = form["nombre"].ToString();
                resultado = form["resultado"].ToString();
                if (form.Files.FirstOrDefault() is { Length: > 0 } f && f.ContentType == "application/pdf")
                {
                    await using var ms = new MemoryStream();
                    await f.CopyToAsync(ms);
                    using var pdf = PdfDocument.Open(ms.ToArray());
                    resultado = (resultado + "\n" + string.Join("\n", pdf.GetPages().Select(pg => string.Join(" ", pg.GetWords().Select(w => w.Text))))).Trim();
                }
            }
            else
            {
                var p = await Http.Cuerpo(c.Request);
                paciente = p.I("paciente_id"); nombre = p.Str("nombre"); resultado = p.Str("resultado");
            }
            if (nombre.Trim().Length < 3 || resultado.Trim().Length < 5) return Http.Error(400, "Completá el nombre del estudio y el resultado.");
            // Solo pacientes que tienen o tuvieron turno con este profesional.
            if (!await db.Turnos.AnyAsync(t => t.PacienteId == paciente && t.ProfesionalId == s.ProfesionalId))
                return Prohibido(db, s, "cargar_resultado", $"paciente {paciente}");
            var e = new Estudio { PacienteId = paciente, ProfesionalId = s.ProfesionalId!.Value, Nombre = nombre.Trim(), Resultado = resultado.Trim() };
            db.Estudios.Add(e);
            Auditar.Registrar(db, s, "cargar_resultado", e.Nombre, "ok", $"paciente {paciente}");
            await db.SaveChangesAsync();
            await Cola.Encolar(db, "explicar_resultado", e.Id, $"explicar:{e.Id}");
            return Http.Json(new Dict { ["id"] = (long)e.Id });
        }).DisableAntiforgery();

        conSesion.MapGet("/medico/estudios", async (HttpContext c, Db db) =>
        {
            var s = S(c);
            if (!Permisos.Tiene(s, "resultados:cargar")) return Prohibido(db, s, "ver_estudios_cargados");
            var l = await db.Estudios.Include(e => e.Paciente).Where(e => e.ProfesionalId == s.ProfesionalId).OrderByDescending(e => e.Fecha).Take(50).ToListAsync();
            return Http.Json(l.Select(e => new Dict { ["id"] = (long)e.Id, ["paciente"] = e.Paciente!.Nombre, ["nombre"] = e.Nombre, ["fecha"] = e.Fecha.ToString("s"), ["estado_explicacion"] = e.EstadoExplicacion }).ToList());
        });

        // El médico cancela un bloque de su agenda: los turnos afectados pasan a reprogramar y el agente propone horarios.
        conSesion.MapPost("/medico/bloquear", async (HttpContext c, Db db) =>
        {
            var s = S(c);
            if (!Permisos.Tiene(s, "agenda:propia")) return Prohibido(db, s, "bloquear_agenda");
            var p = await Http.Cuerpo(c.Request);
            if (!DateTime.TryParse(p.Str("desde"), out var desde) || !DateTime.TryParse(p.Str("hasta"), out var hasta) || hasta <= desde)
                return Http.Error(400, "Indicá desde y hasta.");
            var slots = await db.Slots.Where(x => x.ProfesionalId == s.ProfesionalId && x.Inicio >= desde && x.Inicio < hasta && x.Estado != EstadoSlot.Bloqueado).ToListAsync();
            var turnos = await db.Turnos.Where(t => t.ProfesionalId == s.ProfesionalId && t.Inicio >= desde && t.Inicio < hasta && t.Estado == EstadoTurno.Confirmado).ToListAsync();
            var correlacion = Cola.Correlacion();
            foreach (var x in slots) x.Estado = EstadoSlot.Bloqueado;
            foreach (var t in turnos) t.Estado = EstadoTurno.AReprogramar;
            Auditar.Registrar(db, s, "bloquear_agenda", $"{desde:dd/MM HH:mm} a {hasta:dd/MM HH:mm}", "ok", $"{slots.Count} horarios, {turnos.Count} turnos a reprogramar", correlacion);
            await db.SaveChangesAsync();
            foreach (var t in turnos) await Cola.Encolar(db, "reprogramar", t.Id, $"reprogramar:{t.Id}", correlacion);
            return Http.Json(new Dict { ["horarios"] = (long)slots.Count, ["turnos"] = (long)turnos.Count });
        });

        // ---------- administración ----------
        conSesion.MapGet("/admin/auditoria", async (HttpContext c, Db db, string? q, string? resultado) =>
        {
            var s = S(c);
            if (!Permisos.Tiene(s, "auditoria:ver")) return Prohibido(db, s, "ver_auditoria");
            var l = db.Auditoria.AsQueryable();
            if (!string.IsNullOrEmpty(resultado)) l = l.Where(a => a.Resultado == resultado);
            var lista = await l.OrderByDescending(a => a.Id).Take(400).ToListAsync();
            if (!string.IsNullOrWhiteSpace(q)) lista = lista.Where(a => Texto.Plano($"{a.Actor} {a.Accion} {a.Recurso} {a.Detalle} {a.EnNombreDe}").Contains(Texto.Plano(q))).ToList();
            return Http.Json(lista.Take(200).Select(a => new Dict
            {
                ["fecha"] = a.Fecha.ToString("s"), ["actor"] = a.Actor, ["rol"] = a.Rol, ["en_nombre_de"] = a.EnNombreDe, ["accion"] = a.Accion, ["recurso"] = a.Recurso,
                ["resultado"] = a.Resultado, ["detalle"] = a.Detalle, ["correlacion"] = a.Correlacion,
            }).ToList());
        });

        conSesion.MapGet("/admin/guardrails", async (HttpContext c, Db db) =>
        {
            var s = S(c);
            if (!Permisos.Tiene(s, "guardrails:ver")) return Prohibido(db, s, "ver_guardrails");
            var l = await db.Guardrails.OrderByDescending(g => g.Id).Take(200).ToListAsync();
            return Http.Json(l.Select(g => new Dict { ["fecha"] = g.Fecha.ToString("s"), ["tipo"] = g.Tipo, ["severidad"] = g.Severidad, ["detalle"] = g.Detalle, ["orden_id"] = g.OrdenId, ["correlacion"] = g.Correlacion }).ToList());
        });

        conSesion.MapGet("/admin/agente", async (HttpContext c, Db db, Router router) =>
        {
            var s = S(c);
            if (!Permisos.Tiene(s, "agente:configurar")) return Prohibido(db, s, "ver_agente");
            var trabajos = await db.Trabajos.OrderByDescending(t => t.Id).Take(60).ToListAsync();
            var llamadas = await db.Llamadas.OrderByDescending(l => l.Id).Take(80).ToListAsync();
            var desde = DateTime.Now.AddHours(-24);
            var resumen = await db.Llamadas.Where(l => l.Fecha >= desde).GroupBy(l => new { l.Proveedor, l.Estado })
                .Select(g => new { g.Key.Proveedor, g.Key.Estado, N = g.Count(), Ms = g.Average(x => (double)x.Ms), Tok = g.Sum(x => x.TokensEntrada + x.TokensSalida) }).ToListAsync();
            var nvidia = Cliente.Instancia.Proveedor("nvidia");
            return Http.Json(new Dict
            {
                ["breaker"] = new Dict { ["estado"] = router.Breaker.Estado, ["fallas"] = (long)router.Breaker.Fallas, ["hasta"] = router.Breaker.Hasta?.ToString("s") },
                ["nvidia"] = nvidia.Publico(), ["modelos"] = new Dict { ["local"] = router.ModeloLocal, ["nube"] = router.ModeloNube },
                ["ajustes"] = (await db.Ajustes.ToListAsync()).ToDictionary(a => a.Clave, a => (object?)a.Valor),
                ["cola"] = new Dict
                {
                    ["pendientes"] = (long)await db.Trabajos.CountAsync(t => t.Estado == EstadoTrabajo.Pendiente),
                    ["corriendo"] = (long)await db.Trabajos.CountAsync(t => t.Estado == EstadoTrabajo.Corriendo),
                    ["error"] = (long)await db.Trabajos.CountAsync(t => t.Estado == EstadoTrabajo.Error),
                },
                ["resumen"] = resumen.Select(r => new Dict { ["proveedor"] = r.Proveedor, ["estado"] = r.Estado, ["n"] = (long)r.N, ["ms"] = Math.Round(r.Ms), ["tokens"] = r.Tok }).ToList(),
                ["trabajos"] = trabajos.Select(t => new Dict
                {
                    ["id"] = t.Id, ["tipo"] = t.Tipo, ["recurso"] = (long)t.RecursoId, ["estado"] = t.Estado, ["intentos"] = (long)t.Intentos, ["creado"] = t.Creado.ToString("s"),
                    ["terminado"] = t.Terminado?.ToString("s"), ["resultado"] = t.Resultado, ["error"] = t.Error, ["correlacion"] = t.Correlacion,
                }).ToList(),
                ["llamadas"] = llamadas.Select(l => new Dict
                {
                    ["fecha"] = l.Fecha.ToString("s"), ["tarea"] = l.Tarea, ["proveedor"] = l.Proveedor, ["modelo"] = l.Modelo, ["salio"] = l.SalioDeLaRed, ["ms"] = l.Ms,
                    ["tokens"] = l.TokensEntrada + l.TokensSalida, ["estado"] = l.Estado, ["detalle"] = l.Detalle, ["correlacion"] = l.Correlacion,
                }).ToList(),
            });
        });

        conSesion.MapPost("/admin/ajustes", async (HttpContext c, Db db) =>
        {
            var s = S(c);
            if (!Permisos.Tiene(s, "agente:configurar")) return Prohibido(db, s, "cambiar_ajuste");
            var p = await Http.Cuerpo(c.Request);
            var a = await db.Ajustes.FindAsync(p.Str("clave"));
            if (a == null) return Http.Error(404, "Ajuste desconocido.");
            a.Valor = p.B("valor") ? "true" : "false";
            Auditar.Registrar(db, s, "cambiar_ajuste", a.Clave, "ok", a.Valor);
            await db.SaveChangesAsync();
            return Http.Json(new Dict { ["clave"] = a.Clave, ["valor"] = a.Valor });
        });

        conSesion.MapPost("/admin/breaker/reiniciar", async (HttpContext c, Db db, Router router) =>
        {
            var s = S(c);
            if (!Permisos.Tiene(s, "agente:configurar")) return Prohibido(db, s, "reiniciar_breaker");
            router.Breaker.Reiniciar();
            Auditar.Registrar(db, s, "reiniciar_breaker");
            await db.SaveChangesAsync();
            return Http.Json(new Dict { ["estado"] = router.Breaker.Estado });
        });

        // Encola ya los recordatorios de los turnos de las próximas 48 h (el programador automático mira 24 h).
        conSesion.MapPost("/admin/recordatorios", async (HttpContext c, Db db) =>
        {
            var s = S(c);
            if (!Permisos.Tiene(s, "agente:configurar")) return Prohibido(db, s, "encolar_recordatorios");
            var limite = DateTime.Now.AddHours(48);
            var ids = await db.Turnos.Where(t => t.Estado == EstadoTurno.Confirmado && !t.RecordatorioEnviado && t.Inicio > DateTime.Now && t.Inicio <= limite).Select(t => t.Id).ToListAsync();
            var n = 0;
            foreach (var id in ids) if (await Cola.Encolar(db, "recordatorio", id, $"recordatorio:{id}")) n++;
            Auditar.Registrar(db, s, "encolar_recordatorios", null, "ok", $"{n} nuevos de {ids.Count}");
            await db.SaveChangesAsync();
            return Http.Json(new Dict { ["encolados"] = (long)n, ["turnos"] = (long)ids.Count });
        });

        conSesion.MapPost("/admin/trabajos/{id:long}/reintentar", async (HttpContext c, Db db, long id) =>
        {
            var s = S(c);
            if (!Permisos.Tiene(s, "agente:configurar")) return Prohibido(db, s, "reintentar_trabajo");
            var t = await db.Trabajos.FindAsync(id);
            if (t == null || t.Estado != EstadoTrabajo.Error) return Http.Error(409, "Solo se reintentan trabajos con error.");
            t.Estado = EstadoTrabajo.Pendiente; t.Intentos = 0; t.ProximoIntento = DateTime.Now;
            Auditar.Registrar(db, s, "reintentar_trabajo", $"{t.Tipo} #{t.Id}");
            await db.SaveChangesAsync();
            return Http.Json(new Dict { ["ok"] = true });
        });
    }
}
