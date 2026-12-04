using Microsoft.EntityFrameworkCore;

namespace Vidriera.Datos;

public sealed class Producto
{
    public string Id { get; set; } = "";
    public string Titulo { get; set; } = "";
    public string Categoria { get; set; } = "";
    public string Marca { get; set; } = "";
    public long Precio { get; set; }
    public int Stock { get; set; }
    public double PesoKg { get; set; }
    public int GarantiaMeses { get; set; }
    public string Descripcion { get; set; } = "";
    /// <summary>Atributos de la ficha técnica: {"Bluetooth": "5.3", ...}.</summary>
    public string FichaJson { get; set; } = "{}";
    /// <summary>Stock por variante: {"negro": 10, "rojo": 0}. Vacío si no tiene variantes.</summary>
    public string VariantesJson { get; set; } = "{}";
}

public sealed class Politica
{
    public string Id { get; set; } = "";
    public string Titulo { get; set; } = "";
    public string Texto { get; set; } = "";
    public bool Vigente { get; set; }
    public string Desde { get; set; } = "";
}

/// <summary>Una pregunta de un comprador en una publicación. Su código público (P-0142) es el correlation ID.</summary>
public sealed class Pregunta
{
    public long Id { get; set; }
    public string Codigo => $"P-{Id:0000}";
    public string ProductoId { get; set; } = "";
    public string Comprador { get; set; } = "";
    public string Texto { get; set; } = "";
    /// <summary>web (alguien la escribió en la tienda) o trafico (el generador de compradores).</summary>
    public string Origen { get; set; } = "web";
    public DateTime Creada { get; set; } = DateTime.Now;
    /// <summary>pendiente → procesando → respondida | derivada | error. Borrada si el vendedor la quitó.</summary>
    public string Estado { get; set; } = "pendiente";
    public string? Respuesta { get; set; }
    public DateTime? Respondida { get; set; }
    /// <summary>asistente o vendedor.</summary>
    public string? RespondidaPor { get; set; }
    public string? Version { get; set; }
    public long? EjecucionId { get; set; }
    public string? MotivoDerivacion { get; set; }
    /// <summary>Lo que hizo el vendedor con la respuesta del asistente: aceptada, editada o borrada.</summary>
    public string? Feedback { get; set; }
    public DateTime? FeedbackEn { get; set; }
    /// <summary>Contexto W3C del pedido HTTP que la creó: la traza sigue a través de la cola.</summary>
    public string? Traceparent { get; set; }
}

/// <summary>Una ejecución del agente: en producción, en sombra o en una evaluación.</summary>
public sealed class Ejecucion
{
    public long Id { get; set; }
    public long? PreguntaId { get; set; }
    public long? CorridaId { get; set; }
    public string? CasoId { get; set; }
    public int Repeticion { get; set; }
    public string Version { get; set; } = "";
    /// <summary>produccion, sombra o evaluacion.</summary>
    public string Rol { get; set; } = "produccion";
    public string ProductoId { get; set; } = "";
    public string Texto { get; set; } = "";
    /// <summary>respondida, derivada, bloqueada o error.</summary>
    public string Decision { get; set; } = "";
    public string? Respuesta { get; set; }
    public string? Motivo { get; set; }
    public string Proveedor { get; set; } = "";
    public string Modelo { get; set; } = "";
    public bool Fallback { get; set; }
    public string? MotivoFallback { get; set; }
    public long TokensEntrada { get; set; }
    public long TokensSalida { get; set; }
    public long TokensCache { get; set; }
    public double CostoUsd { get; set; }
    public long Ms { get; set; }
    public int LlamadasModelo { get; set; }
    public int LlamadasTools { get; set; }
    public int DlpRedacciones { get; set; }
    public string PasosJson { get; set; } = "[]";
    public string? TraceId { get; set; }
    public string? Traceparent { get; set; }
    public DateTime Inicio { get; set; } = DateTime.Now;
    /// <summary>null: no se muestreó · pendiente · hecho · error.</summary>
    public string? JuezEstado { get; set; }
    public bool? JuezOk { get; set; }
    public string? JuezJson { get; set; }
}

/// <summary>Registro de auditoría: solo se agrega. Quién hizo qué, y en nombre de quién.</summary>
public sealed class Auditoria
{
    public long Id { get; set; }
    public DateTime Cuando { get; set; } = DateTime.Now;
    public string Actor { get; set; } = "";
    public string Accion { get; set; } = "";
    public string Objeto { get; set; } = "";
    public string Detalle { get; set; } = "";
    public string? TraceId { get; set; }
}

public sealed class EventoDespliegue
{
    public long Id { get; set; }
    public DateTime Cuando { get; set; } = DateTime.Now;
    /// <summary>sombra, canary, porcentaje, promover, rollback, rollback_automatico, cancelar.</summary>
    public string Tipo { get; set; } = "";
    public string Estable { get; set; } = "";
    public string? Candidata { get; set; }
    public int Porcentaje { get; set; }
    public string Motivo { get; set; } = "";
    public string? MetricasJson { get; set; }
    public string Actor { get; set; } = "";
}

/// <summary>Una corrida de evaluación offline: un dataset, varias versiones, k repeticiones.</summary>
public sealed class Corrida
{
    public long Id { get; set; }
    public DateTime Inicio { get; set; } = DateTime.Now;
    public DateTime? Fin { get; set; }
    public string Dataset { get; set; } = "";
    public string VersionesJson { get; set; } = "[]";
    /// <summary>Hash de cada manifiesto al momento de la corrida: si después cambia el prompt, se nota.</summary>
    public string HashesJson { get; set; } = "{}";
    public int K { get; set; } = 1;
    public string Juez { get; set; } = "";
    /// <summary>corriendo, terminada, error, cancelada.</summary>
    public string Estado { get; set; } = "corriendo";
    public int Total { get; set; }
    public int Hechas { get; set; }
    public string? ResultadoJson { get; set; }
    public string? Error { get; set; }
}

public sealed class Ajuste
{
    public string Clave { get; set; } = "";
    public string Valor { get; set; } = "";
}

public sealed class Db(DbContextOptions<Db> o) : DbContext(o)
{
    public DbSet<Producto> Productos => Set<Producto>();
    public DbSet<Politica> Politicas => Set<Politica>();
    public DbSet<Pregunta> Preguntas => Set<Pregunta>();
    public DbSet<Ejecucion> Ejecuciones => Set<Ejecucion>();
    public DbSet<Auditoria> Auditoria => Set<Auditoria>();
    public DbSet<EventoDespliegue> Despliegues => Set<EventoDespliegue>();
    public DbSet<Corrida> Corridas => Set<Corrida>();
    public DbSet<Ajuste> Ajustes => Set<Ajuste>();

    protected override void OnModelCreating(ModelBuilder m)
    {
        m.Entity<Ajuste>().HasKey(a => a.Clave);
        m.Entity<Pregunta>().HasIndex(p => new { p.Estado, p.Id });
        m.Entity<Pregunta>().HasIndex(p => p.ProductoId);
        m.Entity<Ejecucion>().HasIndex(e => new { e.Rol, e.Inicio });
        m.Entity<Ejecucion>().HasIndex(e => e.CorridaId);
        m.Entity<Ejecucion>().HasIndex(e => e.JuezEstado);
    }

    public async Task<string?> Ajuste(string clave) => (await Ajustes.FindAsync(clave))?.Valor;

    public async Task Ajustar(string clave, string valor)
    {
        var a = await Ajustes.FindAsync(clave);
        if (a == null) Ajustes.Add(new Ajuste { Clave = clave, Valor = valor });
        else a.Valor = valor;
        await SaveChangesAsync();
    }
}
