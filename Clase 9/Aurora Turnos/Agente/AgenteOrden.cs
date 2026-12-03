using System.Globalization;
using Aurora.Api;
using Aurora.Datos;
using MesaYa.Comun;

namespace Aurora.Agente;

/// <summary>
/// El agente que agenda una orden ya extraída. Corre en el modelo local (trabaja con datos de un paciente) y sus tools
/// ejecutan con el permiso efectivo = quien subió la orden ∩ cuenta de servicio del agente. Solo ve los campos validados,
/// nunca el texto del documento. reservar_turno se le ofrece únicamente si la orden pasó todas las validaciones.
/// </summary>
public sealed class AgenteOrden(Db db, Router router, Sesion sesion, HashSet<string> permisos, Orden orden, string especialidad, Trabajo t)
{
    const int MaxPasos = 5;
    readonly CultureInfo ar = CultureInfo.GetCultureInfo("es-AR");
    readonly HashSet<int> vistos = [];

    static Dict Tool(string nombre, string desc, Dict props, params string[] req) => new()
    {
        ["type"] = "function",
        ["function"] = new Dict { ["name"] = nombre, ["description"] = desc, ["parameters"] = new Dict { ["type"] = "object", ["properties"] = props, ["required"] = req.Cast<object?>().ToList() } },
    };

    List<Dict> Tools(bool puedeReservar)
    {
        var t = new List<Dict>
        {
            Tool("buscar_disponibilidad", "Horarios libres de la especialidad de la orden, desde una cantidad de días a partir de hoy.",
                new Dict { ["desde_dias"] = new Dict { ["type"] = "integer", ["minimum"] = 0, ["maximum"] = 28 } }),
            Tool("proponer_horarios", "Deja propuestos hasta 3 horarios (ids vistos en buscar_disponibilidad) para que el paciente elija. Termina el trabajo.",
                new Dict { ["slot_ids"] = new Dict { ["type"] = "array", ["items"] = new Dict { ["type"] = "integer" }, ["maxItems"] = 3 } }, "slot_ids"),
        };
        if (puedeReservar)
            t.Insert(1, Tool("reservar_turno", "Reserva un horario (id visto en buscar_disponibilidad) para el paciente de la orden. Termina el trabajo.",
                new Dict { ["slot_id"] = new Dict { ["type"] = "integer" } }, "slot_id"));
        return t;
    }

    public async Task<string> Correr(bool puedeReservar, Dict extraccion)
    {
        var mensajes = Cliente.M(
            "Sos el agente de turnos del Centro Médico Aurora. Tenés que agendar una orden médica ya validada. Hoy es " + DateTime.Today.ToString("dddd d 'de' MMMM 'de' yyyy", ar) + ". " +
            (puedeReservar
                ? "Buscá disponibilidad y reservá el primer horario razonable (dentro de los próximos días hábiles, en horario de atención)."
                : "Buscá disponibilidad y proponé los 3 primeros horarios razonables: no podés reservar.") +
            " Usá solo ids que hayas visto en buscar_disponibilidad.",
            $"Orden validada: especialidad {especialidad}; estudio: {extraccion.S("estudio") ?? "no indicado"}; médico que la pidió: {extraccion.S("medico") ?? "no indicado"}.");
        for (var paso = 0; paso < MaxPasos; paso++)
        {
            var r = await router.Local("agendar_orden", mensajes, t.Id, t.Correlacion, tools: Tools(puedeReservar), maxTokens: 300);
            var llamadas = r.Datos.Ds("tool_calls");
            var crudas = r.Datos.Ds("tool_calls_crudas");
            if (llamadas.Count == 0) break;
            mensajes.Add(new Dict { ["role"] = "assistant", ["content"] = r.Texto, ["tool_calls"] = crudas });
            for (var i = 0; i < llamadas.Count; i++)
            {
                var (salida, fin) = await Ejecutar(llamadas[i].Str("nombre"), llamadas[i].O("argumentos") ?? new Dict(), puedeReservar);
                if (fin != null) return fin;
                mensajes.Add(new Dict { ["role"] = "tool", ["tool_call_id"] = crudas.ElementAtOrDefault(i)?.Str("id") ?? $"call_{i}", ["content"] = J.Serializar(salida) });
            }
        }
        // El modelo no cerró el trabajo: se proponen los primeros horarios libres (camino determinista).
        var libres = AgendaServicio.Libres(db, especialidad, DateTime.Now.AddHours(2), DateTime.Now.AddDays(28)).Take(3).ToList();
        Proponer(libres.Select(s => s.Id).ToList());
        return "el agente no cerró: se propusieron los 3 primeros horarios";
    }

    async Task<(object salida, string? fin)> Ejecutar(string nombre, Dict args, bool puedeReservar)
    {
        switch (nombre)
        {
            case "buscar_disponibilidad":
            {
                var desde = DateTime.Today.AddDays(args.I("desde_dias", 0));
                if (desde < DateTime.Now.AddHours(2)) desde = DateTime.Now.AddHours(2);
                var libres = AgendaServicio.Libres(db, especialidad, desde, desde.AddDays(10)).Take(8).ToList();
                foreach (var s in libres) vistos.Add(s.Id);
                return (new Dict
                {
                    ["especialidad"] = especialidad,
                    ["horarios"] = libres.Select(s => new Dict { ["slot_id"] = (long)s.Id, ["cuando"] = s.Inicio.ToString("dddd d/M HH:mm", ar), ["profesional"] = s.Profesional!.Nombre }).ToList(),
                }, null);
            }
            case "reservar_turno":
            {
                // Doble control: aunque el modelo invente la llamada, sin la habilitación no se ejecuta.
                if (!puedeReservar) return (new Dict { ["error"] = "No está habilitado reservar en esta orden." }, null);
                var slot = args.I("slot_id");
                if (!vistos.Contains(slot)) return (new Dict { ["error"] = "Ese id no salió de buscar_disponibilidad." }, null);
                // Una reserva por orden: si el trabajo se reintenta, la misma clave devuelve el turno ya creado.
                var r = await AgendaServicio.Reservar(db, Sesion.Agente(sesion), permisos, orden.PacienteId, slot, "agente",
                    claveIdem: $"orden:{orden.Id}:reserva", ordenId: orden.Id, correlacion: t.Correlacion, comoAgente: true);
                if (!r.Ok) return (new Dict { ["error"] = r.Mensaje }, null);
                orden.TurnoId = r.Turno!.Id;
                return (new Dict(), $"reservó {r.Turno.Codigo}{(r.Reutilizado ? " (clave reutilizada)" : "")}");
            }
            case "proponer_horarios":
            {
                var ids = (args.G("slot_ids") as List<object?> ?? []).Select(x => J.Num(x)).OfType<double>().Select(x => (int)x).Where(vistos.Contains).Distinct().Take(3).ToList();
                if (ids.Count == 0) return (new Dict { ["error"] = "Proponé ids que hayas visto en buscar_disponibilidad." }, null);
                Proponer(ids);
                return (new Dict(), $"propuso {ids.Count} horarios");
            }
        }
        return (new Dict { ["error"] = $"No existe la herramienta {nombre}." }, null);
    }

    void Proponer(List<int> ids)
    {
        var slots = db.Slots.Where(s => ids.Contains(s.Id)).OrderBy(s => s.Inicio).ToList();
        orden.Propuestas = J.Serializar(slots.Select(s => new Dict
        {
            ["slot_id"] = (long)s.Id, ["inicio"] = s.Inicio.ToString("s"), ["profesional"] = db.Profesionales.Find(s.ProfesionalId)!.Nombre,
        }).ToList());
    }
}
