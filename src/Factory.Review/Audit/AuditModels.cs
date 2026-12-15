namespace Factory.Review.Audit;

/// <summary>
/// A single finding from an auditor.
/// </summary>
public sealed record AuditFinding(
    string Gravedad,
    string Regla,
    string Evidencia,
    string Arreglo,
    string Auditor);

/// <summary>
/// Specification for an auditor agent.
/// </summary>
public sealed record AuditorSpec(
    string Name,
    string PromptPath);

/// <summary>
/// Report from running the audit panel.
/// </summary>
public sealed record AuditReport(
    IReadOnlyList<AuditFinding> Findings,
    IReadOnlyList<string> CaidosAuditors,
    int Graves,
    int Medias,
    int Leves);