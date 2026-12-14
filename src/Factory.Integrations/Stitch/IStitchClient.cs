namespace Factory.Integrations.Stitch;

using System.Diagnostics;

public interface IStitchClient
{
    bool IsConfigured { get; }
    Task<StitchResult> GenerateAsync(string prompt, string outDir, CancellationToken ct);
}

public sealed record StitchResult(
    bool Ok,
    string[] Screens,
    string[] Images,
    string? Error);

public delegate Task<(int Exit, string Out, string Err)> StitchProcessRunner(ProcessStartInfo psi, CancellationToken ct);
