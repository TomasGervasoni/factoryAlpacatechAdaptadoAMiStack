namespace Factory.Orchestration.PhaseRunners;

using Factory.Core;
using Factory.Core.Abstractions;
using Factory.Core.Models;
using Factory.Core.Services;
using Factory.Integrations.Stitch;
using Microsoft.Extensions.Logging;
using System.Text.Json;

public sealed class DesignPhaseRunner : IPhaseRunner
{
    private readonly IAgent _designAgent;
    private readonly IArtifactStore _artifactStore;
    private readonly ILogger<DesignPhaseRunner> _logger;
    private readonly PromptLibrary _prompts;
    private readonly IStitchClient _stitchClient;
    private readonly Func<IReadOnlyList<AuditorSpec>, string, CancellationToken, Task<AuditReport>> _auditPanelRunner;
    private readonly bool _offline;
    private readonly RepoContext _repoContext;

    public RunPhase Phase => RunPhase.Design;

    public DesignPhaseRunner(
        IAgent designAgent,
        IArtifactStore artifactStore,
        ILogger<DesignPhaseRunner> logger,
        PromptLibrary prompts,
        IStitchClient stitchClient,
        Func<IReadOnlyList<AuditorSpec>, string, CancellationToken, Task<AuditReport>> auditPanelRunner,
        bool offline = false,
        RepoContext? repoContext = null)
    {
        _designAgent = designAgent;
        _artifactStore = artifactStore;
        _logger = logger;
        _prompts = prompts;
        _stitchClient = stitchClient;
        _auditPanelRunner = auditPanelRunner;
        _offline = offline;
        _repoContext = repoContext ?? new RepoContext(Directory.GetCurrentDirectory());
    }

    public async Task<PhaseResult> ExecuteAsync(Run run, CancellationToken ct)
    {
        var startTime = DateTime.UtcNow;

        try
        {
            // Check if design phase should be skipped
            var mode = run.Metadata.GetValueOrDefault("mode")?.ToString() ?? "medida";
            if (_offline || mode.Equals("base", StringComparison.OrdinalIgnoreCase))
            {
                _logger.LogInformation("Design phase skipped (offline={Offline}, mode={Mode})", _offline, mode);
                var skippedManifest = new DesignManifest("skipped", [], [], null);
                var manifestPath = await SaveManifestAsync(run.Id, skippedManifest, ct);
                return new PhaseResult(
                    Success: true,
                    OutputPath: manifestPath,
                    ErrorMessage: null,
                    Duration: DateTime.UtcNow - startTime,
                    Artifacts: new Dictionary<string, object>
                    {
                        ["manifest"] = manifestPath,
                        ["status"] = "skipped"
                    });
            }

            // Load spec artifacts
            var specContent = await _artifactStore.LoadAsync(run.Id, "spec", "spec.md", ct);
            var criteriaContent = await _artifactStore.LoadAsync(run.Id, "spec", "criteria.json", ct);
            var contextContent = await _artifactStore.LoadAsync(run.Id, "spec", "context.json", ct);

            if (specContent == null)
            {
                throw new InvalidOperationException("Spec artifacts not found. Run Spec phase first.");
            }

            var title = run.Metadata.GetValueOrDefault("title")?.ToString() ?? run.FeatureId;
            var description = run.Metadata.GetValueOrDefault("description")?.ToString() ?? "";

            // Step 1: Run director to create brief.md
            var briefMarkdown = await RunDirectorAsync(run, specContent, criteriaContent, contextContent, title, description, ct);
            var briefPath = await _artifactStore.SaveAsync(run.Id, "design", "brief.md", briefMarkdown, ct);

            // Step 2: Run Stitch (with rework loop for grave findings)
            var stitchPrompt = await BuildStitchPromptAsync(briefMarkdown, ct);
            var stitchPromptPath = await _artifactStore.SaveAsync(run.Id, "design", "stitch-prompt.md", stitchPrompt, ct);

            var maxRounds = 3; // Initial + 2 rework rounds
            StitchResult? lastStitchResult = null;
            AuditReport? lastAuditReport = null;

            for (int round = 1; round <= maxRounds; round++)
            {
                _logger.LogInformation("Design round {Round} for run {RunId}", round, run.Id);

                // Call Stitch
                // ReadOnly: no escribir en el repo ni en el cwd, usar el directorio de artefactos del run.
                var designOutDir = _repoContext.ReadOnly
                    ? Path.GetDirectoryName(Path.GetFullPath(await _artifactStore.SaveAsync(run.Id, "design", ".outdir", string.Empty, ct)))!
                    : Path.Combine(_repoContext.RepoPath, "design", run.Id);

                Directory.CreateDirectory(designOutDir);

                var stitchResult = _stitchClient.IsConfigured
                    ? await _stitchClient.GenerateAsync(stitchPrompt, designOutDir, ct)
                    : new StitchResult(false, [], [], "STITCH_API_KEY not configured");

                lastStitchResult = stitchResult;

                if (!stitchResult.Ok)
                {
                    _logger.LogWarning("Stitch generation failed: {Error}", stitchResult.Error);
                    // In manual mode, save prompt and return success
                    var manualManifest = new DesignManifest("manual", [], [], stitchResult.Error);
                    var manifestPath = await SaveManifestAsync(run.Id, manualManifest, ct);
                    
                    // Save audit.json (empty)
                    var emptyAudit = new AuditReport([], [], 0, 0, 0);
                    await SaveAuditAsync(run.Id, emptyAudit, ct);

                    return new PhaseResult(
                        Success: true,
                        OutputPath: manifestPath,
                        ErrorMessage: null,
                        Duration: DateTime.UtcNow - startTime,
                        Artifacts: new Dictionary<string, object>
                        {
                            ["manifest"] = manifestPath,
                            ["stitch_prompt"] = stitchPromptPath,
                            ["status"] = "manual",
                            ["error"] = stitchResult.Error ?? "Unknown error"
                        });
                }

                // Step 3: Run audit panel
                var material = BuildAuditMaterial(stitchResult, briefMarkdown, designOutDir);
                var auditors = GetDefaultAuditors();
                var auditReport = await _auditPanelRunner(auditors, material, ct);
                lastAuditReport = auditReport;

                await SaveAuditAsync(run.Id, auditReport, ct);

                // Check if we need to rework
                var hasGrave = auditReport.Graves > 0;
                if (hasGrave && round < maxRounds)
                {
                    _logger.LogInformation("Grave findings ({Count}), reworking...", auditReport.Graves);
                    // Add grave findings to stitch prompt for rework
                    stitchPrompt = AddFindingsToPrompt(stitchPrompt, auditReport.Findings.Where(f => f.Gravedad.Equals("grave", StringComparison.OrdinalIgnoreCase)).ToArray());
                    await _artifactStore.SaveAsync(run.Id, "design", $"stitch-prompt-round{round+1}.md", stitchPrompt, ct);
                    continue;
                }

                // No grave findings or max rounds reached
                break;
            }

            // Final manifest
            var finalStatus = lastStitchResult?.Ok == true ? "generated" : "manual";
            var finalManifest = new DesignManifest(
                finalStatus,
                lastStitchResult?.Screens ?? [],
                lastStitchResult?.Images ?? [],
                lastStitchResult?.Error);

            var finalManifestPath = await SaveManifestAsync(run.Id, finalManifest, ct);

            object? auditInfo = null;
            if (lastAuditReport != null)
            {
                auditInfo = new
                {
                    Graves = lastAuditReport.Graves,
                    Medias = lastAuditReport.Medias,
                    Leves = lastAuditReport.Leves,
                    CaidosAuditors = lastAuditReport.CaidosAuditors
                };
            }

            return new PhaseResult(
                Success: true,
                OutputPath: finalManifestPath,
                ErrorMessage: null,
                Duration: DateTime.UtcNow - startTime,
                Artifacts: new Dictionary<string, object>
                {
                    ["manifest"] = finalManifestPath,
                    ["stitch_prompt"] = stitchPromptPath,
                    ["brief"] = briefPath,
                    ["status"] = finalStatus,
                    ["screens"] = lastStitchResult?.Screens ?? [],
                    ["images"] = lastStitchResult?.Images ?? [],
                    ["audit"] = auditInfo!
                });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Design phase failed for run {RunId}", run.Id);
            return new PhaseResult(
                Success: false,
                OutputPath: null,
                ErrorMessage: ex.Message,
                Duration: DateTime.UtcNow - startTime,
                Artifacts: new Dictionary<string, object>());
        }
    }

    private async Task<string> RunDirectorAsync(
        Run run,
        string specContent,
        string? criteriaContent,
        string? contextContent,
        string title,
        string description,
        CancellationToken ct)
    {
        var directorPrompt = _prompts.Load("design/director.md");
        if (string.IsNullOrWhiteSpace(directorPrompt))
        {
            directorPrompt = "You are a Design Director. Create a comprehensive design brief from the specification.";
        }

        var context = new Dictionary<string, object>
        {
            ["feature_id"] = run.FeatureId,
            ["run_id"] = run.Id,
            ["spec"] = specContent,
            ["criteria"] = string.IsNullOrWhiteSpace(criteriaContent) ? "{}" : criteriaContent,
            ["context"] = string.IsNullOrWhiteSpace(contextContent) ? "{}" : contextContent,
            ["title"] = title,
            ["description"] = description,
            ["system_prompt"] = directorPrompt
        };

        var prompt = $"Feature: {title}\n\nDescription: {description}\n\nCreate a design brief (brief.md) that Stitch can use to generate screens. Include: target audience, key screens, user flows, design principles, and any constraints.";

        var result = await _designAgent.ExecuteStructuredAsync<DirectorOutput>(prompt, context, ct);
        return result?.BriefMarkdown ?? "# Design Brief\n\nNo brief generated.";
    }

    private async Task<string> BuildStitchPromptAsync(string briefMarkdown, CancellationToken ct)
    {
        var designSystemPrompt = _prompts.Load("design/system.md");
        if (string.IsNullOrWhiteSpace(designSystemPrompt))
        {
            designSystemPrompt = "You are a Senior Designer. Create a Stitch prompt from the design brief.";
        }

        var context = new Dictionary<string, object>
        {
            ["brief"] = briefMarkdown,
            ["system_prompt"] = designSystemPrompt
        };

        var prompt = $"Design Brief:\n{briefMarkdown}\n\nCreate a detailed prompt for Google Stitch to generate the UI screens. Return as plain English prompt.";

        var result = await _designAgent.ExecuteStructuredAsync<StitchPromptOutput>(prompt, context, ct);
        return result?.StitchPrompt ?? "Design a modern web interface based on the brief.";
    }

    private string BuildAuditMaterial(StitchResult stitchResult, string briefMarkdown, string outDir)
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("=== DESIGN BRIEF ===");
        sb.AppendLine(briefMarkdown);
        sb.AppendLine();
        sb.AppendLine("=== STITCH OUTPUT ===");
        sb.AppendLine($"Screens: {string.Join(", ", stitchResult.Screens)}");
        sb.AppendLine($"Images: {string.Join(", ", stitchResult.Images)}");
        if (!string.IsNullOrWhiteSpace(stitchResult.Error))
        {
            sb.AppendLine($"Error: {stitchResult.Error}");
        }

        // Los auditores deben ver el contenido generado, no solo los nombres de archivo.
        foreach (var screen in stitchResult.Screens)
        {
            var path = Path.IsPathRooted(screen) ? screen : Path.Combine(outDir, screen);
            if (!File.Exists(path))
            {
                continue;
            }

            var html = File.ReadAllText(path);
            sb.AppendLine();
            sb.AppendLine($"=== SCREEN {screen} ===");
            sb.AppendLine(html.Length > 12000 ? html[..12000] + "\n[...truncado]" : html);
        }

        return sb.ToString();
    }

    private IReadOnlyList<AuditorSpec> GetDefaultAuditors()
    {
        return new[]
        {
            new AuditorSpec("impeccable", "skills/impeccable/auditor.md"),
            new AuditorSpec("taste-skill", "skills/taste-skill/auditor.md"),
            new AuditorSpec("ui-ux-pro-max", "skills/ui-ux-pro-max/auditor.md"),
            new AuditorSpec("referencias", "skills/referencias/auditor.md"),
            new AuditorSpec("emil-kowalski", "skills/emil-kowalski/auditor.md")
        };
    }

    private string AddFindingsToPrompt(string prompt, AuditFinding[] graveFindings)
    {
        if (graveFindings.Length == 0) return prompt;

        var sb = new System.Text.StringBuilder();
        sb.AppendLine(prompt);
        sb.AppendLine();
        sb.AppendLine("=== REWORK REQUIRED ===");
        sb.AppendLine("The following grave findings must be addressed:");
        foreach (var finding in graveFindings)
        {
            sb.AppendLine($"- [{finding.Gravedad}] {finding.Regla}: {finding.Evidencia} -> {finding.Arreglo}");
        }
        sb.AppendLine("Update the design to fix these issues.");
        return sb.ToString();
    }

    private async Task<string> SaveManifestAsync(string runId, DesignManifest manifest, CancellationToken ct)
    {
        var json = JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true });
        return await _artifactStore.SaveAsync(runId, "design", "manifest.json", json, ct);
    }

    private async Task SaveAuditAsync(string runId, AuditReport report, CancellationToken ct)
    {
        var json = JsonSerializer.Serialize(new
        {
            report.Findings,
            report.CaidosAuditors,
            report.Graves,
            report.Medias,
            report.Leves
        }, new JsonSerializerOptions { WriteIndented = true });
        await _artifactStore.SaveAsync(runId, "design", "audit.json", json, ct);
    }

    private sealed record DirectorOutput(string BriefMarkdown);
    private sealed record StitchPromptOutput(string StitchPrompt);

    private sealed record DesignManifest(
        string Status,
        string[] Screens,
        string[] Images,
        string? Error);
}