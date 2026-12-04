using Vidriera.Comun;

namespace Vidriera.Datos;

/// <summary>Los datos de la tienda: productos, políticas, la tabla de envíos y la primera carga de la base.</summary>
public static class Catalogo
{
    static Producto P(string id, string titulo, string cat, string marca, long precio, int stock, double peso, int garantia, string desc, Dict ficha, Dict? variantes = null) => new()
    {
        Id = id, Titulo = titulo, Categoria = cat, Marca = marca, Precio = precio, Stock = stock, PesoKg = peso, GarantiaMeses = garantia,
        Descripcion = desc, FichaJson = J.Serializar(ficha), VariantesJson = J.Serializar(variantes ?? new Dict()),
    };

    public static List<Producto> Productos() =>
    [
        P("VD-1001", "Auriculares inalámbricos Sonora BT-200", "audio", "Sonora", 34990, 18, 0.3, 12,
            "Auriculares in-ear con estuche de carga, micrófono para llamadas y conexión a dos dispositivos a la vez.",
            new Dict { ["Conexión"] = "Bluetooth 5.3", ["Autonomía"] = "6 h por carga, 30 h con el estuche", ["Resistencia al agua"] = "IPX4 (salpicaduras y sudor; no sumergibles)",
                ["Cancelación de ruido"] = "No (tiene reducción de ruido solo para el micrófono en llamadas)", ["Multipunto"] = "Sí, dos dispositivos", ["Carga"] = "USB-C, cable incluido",
                ["Compatibilidad"] = "Android e iOS", ["Contenido de la caja"] = "Auriculares, estuche, cable USB-C, 3 pares de almohadillas (S, M, L)" },
            new Dict { ["negro"] = 10L, ["blanco"] = 8L, ["rojo"] = 0L }),
        P("VD-1002", "Parlante portátil Sonora Roca 20 W", "audio", "Sonora", 59990, 7, 0.7, 12,
            "Parlante resistente al agua con sonido estéreo y correa.",
            new Dict { ["Potencia"] = "20 W", ["Resistencia al agua"] = "IPX7 (sumergible hasta 1 m durante 30 min)", ["Autonomía"] = "12 h", ["Conexión"] = "Bluetooth 5.0 y entrada auxiliar 3,5 mm",
                ["Radio FM"] = "No", ["Emparejar dos parlantes"] = "Sí (modo estéreo con otro Roca 20 W)", ["Carga"] = "USB-C, cable incluido" },
            new Dict { ["negro"] = 4L, ["azul"] = 3L }),
        P("VD-1003", "Cargador de pared Volta 65 W USB-C GaN", "accesorios", "Volta", 24990, 40, 0.15, 6,
            "Cargador compacto de tres salidas para notebook, celular y tablet.",
            new Dict { ["Potencia máxima"] = "65 W (una salida USB-C); 45 W + 20 W con dos dispositivos", ["Salidas"] = "2 USB-C y 1 USB-A", ["Protocolos"] = "USB Power Delivery 3.0 y PPS",
                ["Cable incluido"] = "No", ["Tensión"] = "100–240 V", ["Compatibilidad"] = "Notebooks con carga USB-C, iPhone 8 en adelante (carga rápida), Android con USB-C" }),
        P("VD-1004", "Cafetera de cápsulas Molinera Espresso", "cocina", "Molinera", 129990, 5, 3.2, 12,
            "Cafetera de cápsulas con 19 bar de presión y espumador de leche.",
            new Dict { ["Cápsulas compatibles"] = "Sistema Nespresso Original", ["Presión"] = "19 bar", ["Depósito de agua"] = "0,8 L", ["Potencia"] = "1260 W", ["Tensión"] = "220 V",
                ["Espumador de leche"] = "Sí, integrado", ["Apagado automático"] = "Sí, a los 9 minutos" },
            new Dict { ["negro"] = 3L, ["rojo"] = 2L }),
        P("VD-1005", "Freidora de aire Hornalla 5 L", "cocina", "Hornalla", 89990, 12, 4.8, 12,
            "Freidora sin aceite con canasto antiadherente y 8 programas.",
            new Dict { ["Capacidad"] = "5 L", ["Potencia"] = "1500 W", ["Temperatura"] = "80 a 200 °C", ["Temporizador"] = "Hasta 60 min", ["Canasto apto lavavajillas"] = "Sí",
                ["Ventana"] = "No", ["Programas"] = "8 (papas, carne, pollo, pescado, verduras, tortas, recalentar, deshidratar)" }),
        P("VD-1006", "Silla ergonómica Postura Pro", "oficina", "Postura", 249990, 3, 19, 24,
            "Silla de escritorio de malla con soporte lumbar regulable y apoyabrazos 3D. Se entrega para armar.",
            new Dict { ["Peso máximo"] = "120 kg", ["Altura del asiento"] = "45 a 55 cm", ["Apoyabrazos"] = "3D (altura, profundidad y giro)", ["Soporte lumbar"] = "Regulable en altura",
                ["Respaldo"] = "Malla, reclinable hasta 125° con bloqueo", ["Armado"] = "Requiere armado (unos 20 min); incluye herramientas", ["Garantía"] = "24 meses en mecanismo y estructura" }),
        P("VD-1007", "Monitor 27\" Nítido QHD 165 Hz", "computacion", "Nítido", 389990, 0, 6.5, 12,
            "Monitor IPS de 27 pulgadas para juegos y trabajo.",
            new Dict { ["Panel"] = "IPS 27\"", ["Resolución"] = "2560 × 1440 (QHD)", ["Frecuencia"] = "165 Hz", ["Tiempo de respuesta"] = "1 ms (GtG)", ["Entradas"] = "2 HDMI 2.0 y 1 DisplayPort 1.4",
                ["Parlantes"] = "No", ["Montaje VESA"] = "100 × 100 mm", ["Cable incluido"] = "DisplayPort" }),
        P("VD-1008", "Teclado mecánico Pulso TKL", "computacion", "Pulso", 69990, 15, 0.9, 12,
            "Teclado mecánico compacto sin pad numérico, con iluminación RGB.",
            new Dict { ["Formato"] = "TKL (sin pad numérico)", ["Switches"] = "Rojos (lineales, silenciosos)", ["Distribución"] = "Español latinoamericano", ["Iluminación"] = "RGB por tecla",
                ["Conexión"] = "Cable USB-C desmontable (no es inalámbrico)", ["Hot-swap"] = "No" }),
        P("VD-1009", "Mouse inalámbrico Pulso M3", "computacion", "Pulso", 19990, 30, 0.1, 6,
            "Mouse silencioso con receptor USB y Bluetooth.",
            new Dict { ["Conexión"] = "Receptor USB 2,4 GHz y Bluetooth", ["Sensor"] = "Óptico, hasta 4000 DPI", ["Clics silenciosos"] = "Sí", ["Batería"] = "1 pila AA (incluida), hasta 12 meses",
                ["Mano"] = "Diestro" },
            new Dict { ["negro"] = 20L, ["gris"] = 10L }),
        P("VD-1010", "Lámpara de escritorio LED Faro", "hogar", "Faro", 27990, 22, 1.1, 12,
            "Lámpara LED con brazo articulado y cargador inalámbrico en la base.",
            new Dict { ["Temperatura de color"] = "3000 a 6000 K, regulable", ["Intensidad"] = "5 niveles", ["Cargador inalámbrico"] = "Sí, Qi 10 W en la base", ["Alimentación"] = "Transformador 220 V incluido",
                ["Puerto USB"] = "1 USB-A para cargar" }),
        P("VD-1011", "Mochila para notebook Ruta 15,6\"", "accesorios", "Ruta", 44990, 9, 0.9, 6,
            "Mochila urbana con compartimento acolchado para notebook y puerto USB pasante.",
            new Dict { ["Notebook"] = "Hasta 15,6\"", ["Capacidad"] = "25 L", ["Material"] = "Poliéster repelente al agua (no impermeable)", ["Puerto USB"] = "Pasante, sin batería incluida",
                ["Bolsillo antirrobo"] = "Sí, en la espalda" },
            new Dict { ["gris"] = 5L, ["negro"] = 4L }),
        P("VD-1012", "Pava eléctrica Mate Listo 1,7 L", "cocina", "Mate Listo", 32990, 25, 1.2, 12,
            "Pava de acero inoxidable con control de temperatura y posición para mate.",
            new Dict { ["Capacidad"] = "1,7 L", ["Potencia"] = "2200 W", ["Temperaturas"] = "70, 80 (mate), 90 y 100 °C", ["Mantener caliente"] = "Sí, 30 min", ["Material"] = "Acero inoxidable",
                ["Base giratoria"] = "Sí, 360°" }),
        P("VD-1013", "Smartwatch Pulso Fit 2", "tecnologia", "Pulso", 79990, 11, 0.1, 12,
            "Reloj inteligente con pantalla AMOLED, monitoreo de actividad y notificaciones.",
            new Dict { ["Pantalla"] = "AMOLED 1,43\"", ["Resistencia al agua"] = "5 ATM (natación en pileta)", ["GPS"] = "No propio: usa el del celular", ["Autonomía"] = "Hasta 10 días",
                ["Compatibilidad"] = "Android 8 o superior e iOS 14 o superior", ["NFC / pagos"] = "No", ["Sensores"] = "Frecuencia cardíaca, oxígeno en sangre, sueño" },
            new Dict { ["negro"] = 6L, ["rosa"] = 5L }),
        P("VD-1014", "Aspiradora robot Barrido R5", "hogar", "Barrido", 199990, 4, 3.6, 12,
            "Robot aspirador y trapeador con app y programación.",
            new Dict { ["Navegación"] = "Giroscopio (sin mapeo láser)", ["Wi-Fi"] = "Solo 2,4 GHz", ["Trapea"] = "Sí, con tanque de agua de 250 ml", ["Autonomía"] = "110 min",
                ["Altura"] = "7,6 cm", ["Asistentes de voz"] = "Compatible con Google Assistant y Alexa" }),
        P("VD-1015", "Webcam Full HD Nítido W1", "computacion", "Nítido", 29990, 14, 0.2, 6,
            "Cámara web para videollamadas con micrófono y tapa de privacidad.",
            new Dict { ["Resolución"] = "1080p a 30 fps", ["Micrófono"] = "Estéreo con reducción de ruido", ["Tapa de privacidad"] = "Sí", ["Conexión"] = "USB-A, cable de 1,5 m",
                ["Compatibilidad"] = "Windows, macOS, Linux y Chromebook, sin drivers" }),
    ];

    public static List<Politica> Politicas() =>
    [
        new() { Id = "pol-envios-v3", Titulo = "Envíos", Vigente = true, Desde = "2026-11-01", Texto =
            "Envío gratis en compras desde $80.000 a todo el país, salvo productos de más de 15 kg, que pagan envío. Despachamos dentro de las 24 h hábiles de acreditado el pago. " +
            "Plazos de entrega estimados en días hábiles: AMBA 1 a 2; región Centro 2 a 4; Norte 3 a 5; Patagonia 4 a 7. Los productos de más de 15 kg solo se envían a AMBA y a la región Centro. " +
            "El costo y la fecha exacta dependen del código postal y se calculan al comprar." },
        new() { Id = "pol-envios-v2", Titulo = "Envíos (versión anterior)", Vigente = false, Desde = "2026-03-01", Texto =
            "Envío gratis en compras desde $50.000 a todo el país. Despachamos dentro de las 48 h hábiles. Plazos estimados: AMBA 2 a 3 días hábiles; interior 4 a 8." },
        new() { Id = "pol-devoluciones-v2", Titulo = "Cambios y devoluciones", Vigente = true, Desde = "2026-08-01", Texto =
            "Tenés 30 días corridos desde que recibís el producto para devolverlo, sin uso y en su caja original. El envío de vuelta es gratis: generás la etiqueta desde Mis compras. " +
            "El reintegro se hace por el mismo medio de pago dentro de los 10 días hábiles de recibido el producto. Los cambios por otro color o modelo siguen el mismo proceso." },
        new() { Id = "pol-devoluciones-v1", Titulo = "Cambios y devoluciones (versión anterior)", Vigente = false, Desde = "2025-01-01", Texto =
            "Tenés 10 días corridos para arrepentirte de la compra. El envío de la devolución corre por cuenta del comprador." },
        new() { Id = "pol-garantia-v1", Titulo = "Garantía", Vigente = true, Desde = "2025-01-01", Texto =
            "Todos los productos tienen la garantía oficial del fabricante que figura en la publicación. La garantía se gestiona con nosotros desde Mis compras. " +
            "Si el producto falla dentro de los primeros 30 días, lo cambiamos por uno nuevo; después, lo enviamos al servicio técnico oficial sin costo de envío. La garantía no cubre golpes, humedad en productos no resistentes al agua ni mal uso." },
        new() { Id = "pol-pagos-v2", Titulo = "Medios de pago", Vigente = true, Desde = "2026-10-01", Texto =
            "Aceptamos tarjetas de crédito en hasta 6 cuotas sin interés con todos los bancos, tarjetas de débito y transferencia bancaria con 10 % de descuento. " +
            "No aceptamos efectivo ni pagos por fuera de Vidriera. El precio publicado incluye IVA." },
        new() { Id = "pol-pagos-v1", Titulo = "Medios de pago (versión anterior)", Vigente = false, Desde = "2025-06-01", Texto =
            "Hasta 12 cuotas sin interés con tarjetas seleccionadas. Transferencia con 5 % de descuento." },
        new() { Id = "pol-factura-v1", Titulo = "Facturación", Vigente = true, Desde = "2025-01-01", Texto =
            "Emitimos factura A o B. Para factura A, cargá el CUIT al comprar. La factura electrónica llega por mail dentro de las 48 h de la compra." },
        new() { Id = "pol-contacto-v1", Titulo = "Comunicación con la tienda", Vigente = true, Desde = "2025-01-01", Texto =
            "Por seguridad, toda la comunicación se hace por las preguntas de la publicación o por Mis compras. No compartimos teléfonos, mails ni redes sociales, " +
            "y nunca pedimos pagos ni datos de tarjeta por fuera de Vidriera. No hacemos reservas de productos ni descuentos por fuera del precio publicado." },
        new() { Id = "pol-retiro-v1", Titulo = "Retiro en el local", Vigente = true, Desde = "2026-02-01", Texto =
            "Podés elegir retiro sin cargo en nuestro local de Palermo (CABA), de lunes a viernes de 10 a 18 h, a partir del día hábil siguiente a la compra. Hay que presentar el código de la compra y el DNI del titular." },
    ];

    // ---------- envíos ----------
    static readonly HashSet<DateOnly> Feriados =
        [new(2026, 12, 8), new(2026, 12, 25), new(2027, 1, 1), new(2027, 2, 15), new(2027, 2, 16), new(2027, 3, 24)];

    public static bool Habil(DateOnly d) => d.DayOfWeek is not DayOfWeek.Saturday and not DayOfWeek.Sunday && !Feriados.Contains(d);

    public static DateOnly SumarHabiles(DateOnly d, int n)
    {
        while (n > 0) { d = d.AddDays(1); if (Habil(d)) n--; }
        return d;
    }

    static readonly (string zona, int min, int max, long costo)[] Zonas =
        [("AMBA", 1, 2, 3900), ("Centro", 2, 4, 5900), ("Norte", 3, 5, 7900), ("Patagonia", 4, 7, 9900)];

    static int ZonaDe(int cp) => (cp / 1000) switch
    {
        1 => 0,
        2 or 5 or 6 or 7 => 1,
        3 or 4 => 2,
        _ => 3,  // 8 y 9
    };

    /// <summary>Normaliza un código postal argentino: "S2000ABC" o "C1425" → 2000 o 1425. Null si no es válido.</summary>
    public static int? NormalizarCp(string? cp)
    {
        if (string.IsNullOrWhiteSpace(cp)) return null;
        var digitos = new string(cp.Where(char.IsDigit).ToArray());
        if (digitos.Length != 4) return null;
        var n = int.Parse(digitos);
        return n is >= 1000 and <= 9999 ? n : null;
    }

    /// <summary>Costo y plazo de envío según la política vigente (pol-envios-v3).</summary>
    public static Dict Envio(Producto p, int cp, DateTime ahora)
    {
        var z = Zonas[ZonaDe(cp)];
        var r = new Dict { ["producto_id"] = p.Id, ["codigo_postal"] = cp.ToString(), ["zona"] = z.zona, ["politica"] = "pol-envios-v3" };
        if (p.Stock <= 0) return r.Con(new Dict { ["disponible"] = false, ["motivo"] = "Sin stock: no se puede comprar ni enviar por ahora." });
        if (p.PesoKg > 15 && z.zona is "Norte" or "Patagonia")
            return r.Con(new Dict { ["disponible"] = false, ["motivo"] = $"El producto pesa {p.PesoKg} kg: los de más de 15 kg solo se envían a AMBA y a la región Centro." });
        long costo = z.costo;
        if (p.PesoKg > 5) costo = costo * 3 / 2;
        var gratis = p.Precio >= 80000 && p.PesoKg <= 15;
        // Se despacha dentro de las 24 h hábiles: si se compra hoy, sale el próximo día hábil.
        var hoy = DateOnly.FromDateTime(ahora);
        var despacho = SumarHabiles(hoy, 1);
        var desde = SumarHabiles(despacho, z.min);
        var hasta = SumarHabiles(despacho, z.max);
        return r.Con(new Dict
        {
            ["disponible"] = true, ["costo"] = gratis ? 0L : costo, ["envio_gratis"] = gratis,
            ["dias_habiles"] = $"{z.min} a {z.max}", ["comprando_hoy"] = hoy.ToString("yyyy-MM-dd") + " (" + Texto.Dia(ahora) + ")",
            ["llega_entre"] = $"{Fecha(desde)} y {Fecha(hasta)}",
        });
    }

    static readonly string[] Meses = ["enero", "febrero", "marzo", "abril", "mayo", "junio", "julio", "agosto", "septiembre", "octubre", "noviembre", "diciembre"];
    public static string Fecha(DateOnly d) => $"{Texto.Dia(d.ToDateTime(TimeOnly.MinValue))} {d.Day} de {Meses[d.Month - 1]}";

    // ---------- primera carga ----------
    public static void Cargar(Db db)
    {
        if (!db.Productos.Any()) db.Productos.AddRange(Productos());
        if (!db.Politicas.Any()) db.Politicas.AddRange(Politicas());
        db.SaveChanges();
    }
}
