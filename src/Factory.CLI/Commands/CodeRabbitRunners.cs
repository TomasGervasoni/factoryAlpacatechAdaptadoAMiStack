namespace Factory.CLI.Commands;

using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Factory.Core;
using Factory.Core.Abstractions;
using Factory.Verify;

/// <summary>Piezas reales del paso CodeRabbit: ejecutar el CLI y pedir al agente que corrija critical/major.</summary>
internal static class CodeRabbitRunners
{
    internal static string ExePath()
    {
        var env = Environment.GetEnvironmentVariable("CODERABBIT_PATH");
        if (!string.IsNullOrWhiteSpace(env))
        {
            return env;
        }

        var local = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "coderabbit", "coderabbit.exe");
        return File.Exists(local) ? local : "coderabbit";
    }

    internal static CodeRabbitGate.ReviewRunner Review(RepoContext repo, string baseBranch) => async ct =>
    {
        var psi = new ProcessStartInfo
        {
            FileName = ExePath(),
            WorkingDirectory = repo.RepoPath,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        // Sin --use-credits: nunca se aceptan costos.
        foreach (var a in new[] { "review", "--agent", "--base", baseBranch })
        {
            psi.ArgumentList.Add(a);
        }

        using var p = Process.Start(psi) ?? throw new InvalidOperationException("no se pudo iniciar coderabbit");
        var outTask = p.StandardOutput.ReadToEndAsync(ct);
        var errTask = p.StandardError.ReadToEndAsync(ct);
        await p.WaitForExitAsync(ct);
        return (p.ExitCode, await outTask + await errTask);
    };

    // El agente devuelve un array JSON [{path, content}] con el archivo completo corregido; solo se escriben
    // archivos señalados por CodeRabbit y dentro del repo.
    internal static CodeRabbitGate.FixRunner Fix(IAgent agent, RepoContext repo) => async (findings, ct) =>
    {
        var files = findings.Select(f => f.File).Where(f => f.Length > 0).Distinct().ToArray();
        var sb = new StringBuilder("Corregí estos hallazgos críticos/graves de CodeRabbit con el cambio mínimo.\n");
        foreach (var f in findings)
        {
            sb.AppendLine($"- [{f.Severity}] {f.File}: {f.Title}");
        }

        foreach (var file in files)
        {
            var full = Path.Combine(repo.RepoPath, file);
            if (File.Exists(full) && repo.Contains(full))
            {
                sb.AppendLine($"\n=== {file} ===\n{File.ReadAllText(full)}");
            }
        }

        sb.AppendLine("\nDevolvé SOLO un array JSON: [{\"path\":\"<archivo>\",\"content\":\"<contenido completo corregido>\"}].");
        var response = await agent.ExecuteAsync(sb.ToString(), new Dictionary<string, object>(), ct);
        var start = response.IndexOf('[');
        var end = response.LastIndexOf(']');
        if (start < 0 || end <= start)
        {
            return;
        }

        var edits = JsonSerializer.Deserialize<List<Edit>>(response[start..(end + 1)], new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? [];
        foreach (var e in edits.Where(e => files.Contains(e.Path) && !string.IsNullOrEmpty(e.Content)))
        {
            var full = Path.GetFullPath(Path.Combine(repo.RepoPath, e.Path));
            if (repo.Contains(full))
            {
                await File.WriteAllTextAsync(full, e.Content, ct);
            }
        }
    };

    private sealed record Edit(string Path, string Content);
}
