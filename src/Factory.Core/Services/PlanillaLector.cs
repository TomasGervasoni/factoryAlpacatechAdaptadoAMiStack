using MiniExcelLibs;

namespace Factory.Core.Services;

/// <summary>Columnas del cliente, el campo sugerido y filas de ejemplo, para que Tomás confirme el mapeo antes de importar.</summary>
public static class PlanillaLector
{
    public sealed record Columna(string Nombre, string? Sugerido, string[] Ejemplos);

    public sealed record Vista(string Archivo, Columna[] Columnas);

    /// <summary>
    /// Primera planilla (.xlsx o .csv) de la carpeta, o null si no hay. La de clientes es la que empieza con "clientes"
    /// (ej. clientes.xlsx); la de productos es cualquier otra. Así lo busca también importar-datos en el enlatado.
    /// </summary>
    public static string? Buscar(string carpeta, bool clientes = false) =>
        Directory.Exists(carpeta)
            ? Directory.EnumerateFiles(carpeta, "*", SearchOption.TopDirectoryOnly)
                .Where(f => f.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".csv", StringComparison.OrdinalIgnoreCase))
                .Where(f => !Path.GetFileName(f).StartsWith("~$")) // archivo temporal de Excel mientras la planilla está abierta
                .Where(f => Path.GetFileName(f).StartsWith("clientes", StringComparison.OrdinalIgnoreCase) == clientes)
                .OrderBy(f => f, StringComparer.OrdinalIgnoreCase).FirstOrDefault()
            : null;

    // Cuenta separadores fuera de comillas: un ';' dentro de un campo entrecomillado no cambia el separador.
    private static char Separador(string cabecera)
    {
        int comas = 0, puntoYComa = 0; var entre = false;
        foreach (var c in cabecera)
        {
            if (c == '"') entre = !entre;
            else if (!entre && c == ',') comas++;
            else if (!entre && c == ';') puntoYComa++;
        }

        return puntoYComa > comas ? ';' : ',';
    }

    public static Vista? Leer(string carpeta, int filasEjemplo = 3, bool clientes = false)
    {
        var archivo = Buscar(carpeta, clientes);
        if (archivo is null) return null;

        // Los CSV de Excel en español usan ';' como separador.
        var config = archivo.EndsWith(".csv", StringComparison.OrdinalIgnoreCase)
            ? new MiniExcelLibs.Csv.CsvConfiguration { Seperator = Separador(File.ReadLines(archivo).FirstOrDefault() ?? "") == ';' ? ';' : ',' }
            : null;
        var filas = MiniExcel.Query(archivo, useHeaderRow: true, configuration: config).Cast<IDictionary<string, object>>().Take(filasEjemplo).ToList();
        string[] nombres;
        using (var stream = File.OpenRead(archivo))
        {
            nombres = MiniExcel.GetColumns(stream, useHeaderRow: true, excelType: config is null ? ExcelType.XLSX : ExcelType.CSV, configuration: config)?.ToArray() ?? [];
        }

        var sugerido = EnlatadoBase.SugerirMapeo(nombres, clientes);
        var porColumna = sugerido.ToDictionary(kv => kv.Value, kv => kv.Key, StringComparer.OrdinalIgnoreCase);
        var cols = nombres.Select(n => new Columna(
            n,
            porColumna.TryGetValue(n.Trim(), out var campo) ? campo : null,
            filas.Select(f => f.TryGetValue(n, out var v) ? v?.ToString() ?? "" : "").ToArray())).ToArray();
        return new Vista(Path.GetFileName(archivo), cols);
    }

    /// <summary>Del mapeo aceptado (columna → campo o "no usar") al formato de mapeo.json / mapeo-clientes.json (campo → columna).</summary>
    public static Dictionary<string, string> InvertirMapeo(IDictionary<string, string?> columnaACampo, bool clientes = false) =>
        columnaACampo.Where(kv => !string.IsNullOrWhiteSpace(kv.Value) && (clientes ? EnlatadoBase.CamposClientes : EnlatadoBase.CamposDestino).Contains(kv.Value!))
            .GroupBy(kv => kv.Value!).ToDictionary(g => g.Key, g => g.First().Key);
}
