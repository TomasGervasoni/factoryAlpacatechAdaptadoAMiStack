namespace Factory.Review.Audit;

using Factory.Core.Services;
using Factory.Core.Models;

/// <summary>
/// AuditPanel from Factory.Core, re-exported for Review namespace compatibility.
/// </summary>
public sealed class AuditPanel : Factory.Core.Services.AuditPanel
{
    /// <summary>
    /// Initializes a new instance of the <see cref="AuditPanel"/> class.
    /// </summary>
    /// <param name="modelRouter">The model router (null for offline mode).</param>
    /// <param name="prompts">Library for loading auditor prompts.</param>
    /// <param name="maxParallel">Maximum number of auditors to run in parallel (default: 3).</param>
    /// <param name="retryDelay">Function to calculate retry delay for 429 errors. Takes attempt number (1-based) and returns delay.</param>
    /// <param name="offline">Whether to run in offline mode.</param>
    public AuditPanel(
        Factory.Core.Abstractions.IModelRouter? modelRouter,
        Factory.Core.Services.PromptLibrary prompts,
        int maxParallel = 3,
        Func<int, TimeSpan>? retryDelay = null,
        bool offline = false)
        : base(modelRouter, prompts, maxParallel, retryDelay, offline)
    {
    }
}