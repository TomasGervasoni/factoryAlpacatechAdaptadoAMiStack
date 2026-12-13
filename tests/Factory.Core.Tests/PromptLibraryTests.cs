namespace Factory.Core.Tests;

using Factory.Core.Services;
using System.IO;
using Xunit;
using IOPath = System.IO.Path;

public sealed class PromptLibraryTests
{
    [Fact]
    public void Load_ReturnsFileContent()
    {
        using var tempDir = new TempDirectory();
        var promptsDir = IOPath.Combine(tempDir.DirPath, "prompts");
        Directory.CreateDirectory(promptsDir);
        var promptFile = IOPath.Combine(promptsDir, "test.txt");
        File.WriteAllText(promptFile, "Hello World");

        var library = new PromptLibrary(promptsDir);
        var result = library.Load("test.txt");

        Assert.Equal("Hello World", result);
    }

    [Fact]
    public void Load_MissingFile_ReturnsEmpty()
    {
        using var tempDir = new TempDirectory();
        var promptsDir = IOPath.Combine(tempDir.DirPath, "prompts");
        Directory.CreateDirectory(promptsDir);

        var library = new PromptLibrary(promptsDir);
        var result = library.Load("nonexistent.txt");

        Assert.Equal("", result);
    }

    [Fact]
    public void FindRoot_FindsFolderWithSln()
    {
        using var tempDir = new TempDirectory();
        var slnFile = IOPath.Combine(tempDir.DirPath, "Factory.sln");
        File.WriteAllText(slnFile, "");
        var subDir = IOPath.Combine(tempDir.DirPath, "a", "b");
        Directory.CreateDirectory(subDir);

        var result = PromptLibrary.FindRoot(subDir);

        Assert.Equal(IOPath.Combine(tempDir.DirPath, "prompts"), result);
    }

    [Fact]
    public void FindRoot_ReturnsDefaultWhenNoSlnFound()
    {
        using var tempDir = new TempDirectory();
        var subDir = IOPath.Combine(tempDir.DirPath, "a", "b");
        Directory.CreateDirectory(subDir);

        var result = PromptLibrary.FindRoot(subDir);

        Assert.Equal(IOPath.Combine(subDir, "prompts"), result);
    }

    private sealed class TempDirectory : IDisposable
    {
        public string DirPath { get; }
        public TempDirectory()
        {
            DirPath = IOPath.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString());
            Directory.CreateDirectory(DirPath);
        }
        public void Dispose()
        {
            try { Directory.Delete(DirPath, true); } catch { }
        }
    }
}