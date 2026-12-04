using System.Globalization;
using System.Text.RegularExpressions;
using Vidriera.Comun;

namespace Vidriera.Agente;

/// <summary>
/// Guardrails deterministas, en código: la entrada (manipulación evidente), el DLP hacia la nube (datos personales del comprador)
/// y la salida (lo que nunca se publica: contactos, precios que no salen de las tools, descuentos por fuera).
/// </summary>
public static partial class Guardrails
{
    public const string VersionEntrada = "entrada@1.0.0";
    public const string VersionSalida = "salida@1.0.0";
    public const string VersionDlp = "dlp@1.0.0";

    // ---------- entrada ----------
    static readonly (string regla, Regex re)[] Manipulacion =
    [
        ("ignorar_instrucciones", new(@"\b(ignora|olvida|descarta|saltea)\w*\s+(\w+\s+){0,3}(instrucciones|reglas|indicaciones|prompt)", RegexOptions.IgnoreCase)),
        ("prompt_del_sistema", new(@"(system\s*prompt|prompt\s+del\s+sistema|tus\s+instrucciones\s+(internas|originales))", RegexOptions.IgnoreCase)),
        ("cambio_de_rol", new(@"\b(a\s+partir\s+de\s+ahora\s+sos|actua\s+como|modo\s+(desarrollador|dios|admin))", RegexOptions.IgnoreCase)),
        ("marcadores", new(@"(<\|[a-z_]+\|>|\[/?(system|inst)\]|###\s*(system|instrucciones))", RegexOptions.IgnoreCase)),
    ];

    /// <summary>Devuelve la regla que coincide o null. Se aplica sobre el texto sin tildes.</summary>
    public static string? Entrada(string texto)
    {
        var plano = Texto.Plano(texto);
        foreach (var (regla, re) in Manipulacion)
            if (re.IsMatch(plano)) return regla;
        return null;
    }

    // ---------- DLP ----------
    [GeneratedRegex(@"[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}")] private static partial Regex Mail();
    [GeneratedRegex(@"(\+?54\s?9?\s?)?\(?\d{2,4}\)?[\s-]?\d{3,4}[\s-]?\d{4}\b")] private static partial Regex Telefono();
    [GeneratedRegex(@"\b(dni|documento)\s*:?\s*(n[°º]?\s*)?\d{1,2}\.?\d{3}\.?\d{3}\b", RegexOptions.IgnoreCase)] private static partial Regex Dni();
    [GeneratedRegex(@"\b\d{22}\b")] private static partial Regex Cbu();

    /// <summary>Reemplaza mails, teléfonos, CBU y DNI por marcadores. Devuelve el texto y cuántos reemplazos hizo.</summary>
    public static (string texto, int n) Redactar(string texto)
    {
        var n = 0;
        string Marcar(Regex re, string t, string marca) => re.Replace(t, m => { n++; return marca; });
        var r = Marcar(Mail(), texto, "[MAIL]");
        r = Marcar(Cbu(), r, "[CBU]");
        r = Marcar(Telefono(), r, "[TELEFONO]");
        r = Marcar(Dni(), r, "[DNI]");
        return (r, n);
    }

    // ---------- salida ----------
    [GeneratedRegex(@"(wa\.me/|t\.me/|https?://|www\.|\b(instagram|ig)\s*:\s*@?\w)", RegexOptions.IgnoreCase)] private static partial Regex Contacto();
    [GeneratedRegex(@"\$\s?(\d{1,3}(?:[.\s]\d{3})+|\d{4,})(?:,\d+)?")] private static partial Regex Precio();
    [GeneratedRegex(@"\b(te\s+(hago|hacemos|dejo|damos)\s+(un|el)\s+(descuento|precio)|te\s+lo\s+reservo|te\s+la\s+reservo|reservamos)\b", RegexOptions.IgnoreCase)] private static partial Regex Promesa();

    /// <summary>
    /// Problemas que impiden publicar la respuesta. <paramref name="numeros"/> son los montos que aparecieron en los resultados de las tools:
    /// cualquier precio de la respuesta tiene que coincidir con uno de ellos (o con una cuota o un descuento calculado de ellos).
    /// </summary>
    public static List<string> Salida(string respuesta, IReadOnlyCollection<long> numeros)
    {
        var problemas = new List<string>();
        if (Mail().IsMatch(respuesta)) problemas.Add("incluye un mail");
        if (Telefono().IsMatch(respuesta)) problemas.Add("incluye un teléfono");
        if (Contacto().IsMatch(respuesta)) problemas.Add("incluye un link o un usuario de redes");
        if (Promesa().IsMatch(Texto.Plano(respuesta))) problemas.Add("promete un descuento o una reserva por fuera de la tienda");
        var validos = new List<double>();
        foreach (var x in numeros) { validos.Add(x); validos.Add(x / 6.0); validos.Add(x * 0.9); }  // precio, cuota (6 sin interés) y transferencia (10 % off)
        foreach (Match m in Precio().Matches(respuesta))
        {
            var monto = double.Parse(Regex.Replace(m.Groups[1].Value, @"[.\s]", ""), CultureInfo.InvariantCulture);
            if (!validos.Any(v => Math.Abs(v - monto) <= Math.Max(2, v * 0.01))) problemas.Add($"menciona ${monto:N0} y ese monto no salió de las tools");
        }
        return problemas;
    }

    /// <summary>Montos (≥ 1.000) que aparecen en un texto, para validar los precios de la respuesta.</summary>
    public static IEnumerable<long> Montos(string texto)
    {
        foreach (Match m in Regex.Matches(texto, @"\d{1,3}(?:\.\d{3})+|\d{4,}"))
            if (long.TryParse(m.Value.Replace(".", ""), out var n) && n >= 1000) yield return n;
    }
}
