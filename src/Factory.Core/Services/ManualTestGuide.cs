namespace Factory.Core.Services;

using System.Text;
using System.Text.Json;

/// <summary>Guía "click por click" para que el cliente pruebe a mano el sistema entregado (va dentro de qa-notes.md).</summary>
public static class ManualTestGuide
{
    public static string Build(string? criteriaJson)
    {
        var sb = new StringBuilder();
        sb.AppendLine("## Guía de prueba manual (click por click)");
        sb.AppendLine();
        sb.AppendLine("### Antes de empezar");
        sb.AppendLine("1. Abrí una terminal en la carpeta del sistema y ejecutá `dotnet run --project src/Api`.");
        sb.AppendLine("2. Abrí el navegador en la dirección que muestra la terminal (por ejemplo `http://localhost:5000`).");
        sb.AppendLine("3. Iniciá sesión con el usuario administrador que creaste con `crear-admin`.");
        sb.AppendLine("4. Si ves un error al entrar, anotá el texto exacto y pasalo a quien armó el sistema.");
        sb.AppendLine();

        var n = 0;
        if (!string.IsNullOrWhiteSpace(criteriaJson))
        {
            using var doc = JsonDocument.Parse(criteriaJson);
            if (doc.RootElement.TryGetProperty("Criteria", out var items) || doc.RootElement.TryGetProperty("criteria", out items))
            {
                foreach (var c in items.EnumerateArray())
                {
                    var desc = (c.TryGetProperty("Description", out var d) || c.TryGetProperty("description", out d) ? d.GetString() : null) ?? "";
                    if (desc.Length == 0)
                    {
                        continue;
                    }

                    n++;
                    sb.AppendLine($"### Prueba {n}");
                    sb.AppendLine($"1. Pantalla: entrá a la sección del menú donde se usa esta función.");
                    sb.AppendLine($"2. Qué hacer: {desc}");
                    sb.AppendLine("3. Qué escribir: usá datos de prueba simples (por ejemplo un nombre y un número cualquiera).");
                    sb.AppendLine($"4. Qué deberías ver: {desc}");
                    sb.AppendLine("5. Resultado: ☐ Anduvo   ☐ No anduvo (anotá qué viste)");
                    sb.AppendLine();
                }
            }
        }

        if (n == 0)
        {
            sb.AppendLine("No hay criterios de aceptación guardados: probá a mano las funciones del pedido original y anotá qué ves.");
        }

        return sb.ToString();
    }
}
