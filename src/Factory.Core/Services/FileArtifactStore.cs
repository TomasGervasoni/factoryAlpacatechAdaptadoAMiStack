namespace Factory.Core.Services;

using Factory.Core.Abstractions;

public class FileArtifactStore : IArtifactStore
{
    private readonly string _basePath;

    public FileArtifactStore(string basePath)
    {
        _basePath = Path.GetFullPath(basePath);
        Directory.CreateDirectory(_basePath);
    }

    public async Task<string> SaveAsync(string runId, string phase, string name, string content, CancellationToken ct = default)
    {
        var dir = Path.Combine(_basePath, runId, phase);
        Directory.CreateDirectory(dir);

        var filePath = Path.Combine(dir, name);
        var fileDir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(fileDir))
        {
            Directory.CreateDirectory(fileDir);
        }
        await File.WriteAllTextAsync(filePath, content, ct);
        return filePath;
    }

    public async Task<string?> LoadAsync(string runId, string phase, string name, CancellationToken ct = default)
    {
        var filePath = Path.Combine(_basePath, runId, phase, name);
        if (!File.Exists(filePath)) return null;
        return await File.ReadAllTextAsync(filePath, ct);
    }

    public async Task<IReadOnlyList<string>> ListAsync(string runId, string phase, CancellationToken ct = default)
    {
        var dir = Path.Combine(_basePath, runId, phase);
        if (!Directory.Exists(dir)) return Array.Empty<string>();

        return Directory.GetFiles(dir).Select(file => Path.GetFileName(file)).ToArray();
    }
}