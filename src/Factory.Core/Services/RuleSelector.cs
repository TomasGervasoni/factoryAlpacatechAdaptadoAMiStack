namespace Factory.Core.Services;

/// <summary>
/// Selects which rules to include based on task type and content.
/// </summary>
public static class RuleSelector
{
    private static readonly string[] FrontFileExtensions = [".html", ".css", ".js"];
    private static readonly string[] FrontTypes = ["frontend", "ui"];
    private static readonly string[] PaymentKeywords = ["pago", "pagos", "mercadopago", "mercado pago", "checkout", "payment"];

    /// <summary>
    /// Determines if a task is a frontend task based on its type or file extensions.
    /// </summary>
    /// <param name="type">The task type (e.g., "frontend", "ui", "backend").</param>
    /// <param name="files">The files associated with the task.</param>
    /// <returns>True if the task is a frontend task.</returns>
    public static bool IsFrontTask(string type, string[] files)
    {
        if (string.IsNullOrWhiteSpace(type))
        {
            return files.Any(IsFrontEndFile);
        }

        var normalizedType = type.Trim().ToLowerInvariant();
        if (FrontTypes.Contains(normalizedType))
        {
            return true;
        }

        return files.Any(IsFrontEndFile);
    }

    /// <summary>
    /// Determines if the text mentions payment-related concepts.
    /// </summary>
    /// <param name="text">The text to check.</param>
    /// <returns>True if the text mentions payments.</returns>
    public static bool MentionsPayments(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var lowerText = text.ToLowerInvariant();
        return PaymentKeywords.Any(kw => lowerText.Contains(kw));
    }

    private static bool IsFrontEndFile(string file)
    {
        var ext = Path.GetExtension(file).ToLowerInvariant();
        return FrontFileExtensions.Contains(ext);
    }
}
