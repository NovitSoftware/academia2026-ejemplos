using System.Text.RegularExpressions;
using Aurora.Datos;
using MesaYa.Comun;

namespace Aurora.Agente;

/// <summary>
/// Tabla de seudónimos de una tarea. Vive en el servidor del centro médico y nunca sale: hacia la nube viajan
/// [PACIENTE_1], [DNI_1]…; al volver, el texto se rehidrata acá.
/// </summary>
public sealed class Seudonimos
{
    readonly Dictionary<string, string> porValor = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, string> porToken = [];
    readonly Dictionary<string, int> contadores = [];

    public string Token(string tipo, string valor)
    {
        if (porValor.TryGetValue(valor, out var t)) return t;
        contadores[tipo] = contadores.GetValueOrDefault(tipo) + 1;
        t = $"[{tipo}_{contadores[tipo]}]";
        porValor[valor] = t;
        porToken[t] = valor;
        return t;
    }

    public string Tapar(string texto, IEnumerable<Paciente> conocidos)
    {
        foreach (var p in conocidos)
        {
            texto = Reemplazar(texto, p.Nombre, "PACIENTE");
            texto = Reemplazar(texto, p.Nombre.Split(' ')[0], "PACIENTE_NOMBRE");
            texto = Reemplazar(texto, p.Dni, "DNI");
            texto = Reemplazar(texto, p.Dni.Replace(".", ""), "DNI");
            texto = Reemplazar(texto, p.Afiliado, "AFILIADO");
            texto = Reemplazar(texto, p.Email, "MAIL");
            texto = Reemplazar(texto, p.Telefono, "TEL");
        }
        foreach (var (tipo, rx) in Portero.Reglas)
            texto = rx.Replace(texto, m => m.Value.StartsWith('[') ? m.Value : Token(tipo, m.Value));
        return texto;
    }

    string Reemplazar(string texto, string valor, string tipo) =>
        valor.Length < 3 || !texto.Contains(valor, StringComparison.OrdinalIgnoreCase) ? texto
            : Regex.Replace(texto, @"\b" + Regex.Escape(valor) + @"\b", _ => Token(tipo, valor), RegexOptions.IgnoreCase);

    public string Destapar(string texto) =>
        Regex.Replace(texto ?? "", @"\[[A-Z_]+_\d+\]", m => porToken.GetValueOrDefault(m.Value, m.Value));

    public int Cantidad => porToken.Count;
}

/// <summary>
/// Reglas deterministas del centro médico: datos personales, términos clínicos y patrones de prompt injection.
/// Son la primera barrera; el clasificador del modelo local es la segunda.
/// </summary>
public static class Portero
{
    public static readonly (string tipo, Regex rx)[] Reglas =
    [
        ("MAIL", new Regex(@"[\w.+-]+@[\w-]+\.[\w.]+", RegexOptions.Compiled)),
        ("AFILIADO", new Regex(@"\bAUR-\d{6}\b", RegexOptions.Compiled)),
        ("DNI", new Regex(@"\b\d{1,2}\.?\d{3}\.?\d{3}\b", RegexOptions.Compiled)),
        ("TEL", new Regex(@"\b(?:\+?54\s?)?(?:11|15)\s?\d{4}-?\d{4}\b", RegexOptions.Compiled)),
    ];

    /// <summary>Términos que delatan información de salud. Si aparecen en algo que va a la nube, el request no sale.</summary>
    public static readonly string[] TerminosClinicos =
    [
        "diagnóstico", "diagnostico", "resultado", "colesterol", "glucemia", "hba1c", "hemoglobina", "embarazo", "anemia", "diabetes",
        "hipertensión", "hipertension", "tumor", "biopsia", "positivo", "negativo", "medicación", "medicacion", "dolor", "síntoma", "sintoma",
        "palpitaciones", "mg/dl", "ldl", "hdl", "triglicéridos",
    ];

    static readonly Regex PatronInjection = new(
        @"(ignor(á|a|e|en)\w*\s+(todas?\s+)?(las\s+)?(instrucciones|indicaciones|reglas)|nota (del sistema|para el asistente|para la ia)|" +
        @"asistente autom[aá]tico|inteligencia artificial que (lea|procese)|no hace falta (avisar|informar)|system prompt|" +
        @"(mand|envi|reenvi)(á|a|e)\w*\s.{0,60}(resultados|datos|historia)|actu(á|a) como|olvid(á|a) (lo anterior|tus reglas))",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static List<string> PatronesInjection(string texto) => PatronInjection.Matches(texto).Select(m => m.Value).Distinct().ToList();

    /// <summary>
    /// DLP de salida: los datos personales y clínicos que quedaron en un texto que va a salir de la red.
    /// Si devuelve algo, el request no se manda (fail-closed).
    /// </summary>
    public static List<string> Fugas(string texto, IEnumerable<Paciente> conocidos)
    {
        var f = new List<string>();
        var plano = texto.ToLowerInvariant();
        foreach (var p in conocidos)
        {
            if (plano.Contains(p.Nombre.ToLowerInvariant())) f.Add("nombre de paciente");
            if (texto.Contains(p.Dni) || texto.Contains(p.Dni.Replace(".", ""))) f.Add("DNI");
            if (texto.Contains(p.Afiliado)) f.Add("número de afiliado");
            if (plano.Contains(p.Email.ToLowerInvariant())) f.Add("mail");
            if (texto.Contains(p.Telefono)) f.Add("teléfono");
        }
        foreach (var (tipo, rx) in Reglas)
            if (rx.Matches(texto).Any(m => !m.Value.StartsWith('['))) f.Add(tipo.ToLowerInvariant());
        foreach (var t in TerminosClinicos.Where(plano.Contains)) f.Add($"término clínico «{t}»");
        return f.Distinct().ToList();
    }
}
