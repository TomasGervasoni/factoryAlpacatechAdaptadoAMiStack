namespace Factory.Core.Tests;

using Factory.Core;
using Xunit;

public class RepoContextTests
{
    [Fact]
    public void Contains_RelativePathInsideRepo_ReturnsTrue()
    {
        // Arrange
        var tempDir = Path.Combine(Path.GetTempPath(), "repo_test_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempDir);
        Directory.CreateDirectory(Path.Combine(tempDir, "src"));
        
        try
        {
            var repo = new RepoContext(tempDir);

            // Act
            var result = repo.Contains("src/a.cs");

            // Assert
            Assert.True(result);
        }
        finally
        {
            Directory.Delete(tempDir, true);
        }
    }

    [Fact]
    public void Contains_ParentDirectoryOutsideRepo_ReturnsFalse()
    {
        // Arrange
        var tempDir = Path.Combine(Path.GetTempPath(), "repo_test_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempDir);
        
        try
        {
            var repo = new RepoContext(tempDir);

            // Act
            var result = repo.Contains("../fuera.cs");

            // Assert
            Assert.False(result);
        }
        finally
        {
            Directory.Delete(tempDir, true);
        }
    }

    [Fact]
    public void Contains_AbsolutePathOutsideRepo_ReturnsFalse()
    {
        // Arrange
        var tempDir1 = Path.Combine(Path.GetTempPath(), "repo_test_" + Guid.NewGuid().ToString("N")[..8]);
        var tempDir2 = Path.Combine(Path.GetTempPath(), "repo_test_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempDir1);
        Directory.CreateDirectory(tempDir2);
        
        try
        {
            var repo = new RepoContext(tempDir1);
            var outsideFile = Path.Combine(tempDir2, "file.cs");

            // Act
            var result = repo.Contains(outsideFile);

            // Assert
            Assert.False(result);
        }
        finally
        {
            Directory.Delete(tempDir1, true);
            Directory.Delete(tempDir2, true);
        }
    }

    [Fact]
    public void Contains_SiblingFolderWithSamePrefix_ReturnsFalse()
    {
        // Arrange
        var tempDir = Path.Combine(Path.GetTempPath(), "repo_test_" + Guid.NewGuid().ToString("N")[..8]);
        var siblingDir = tempDir + "2";
        Directory.CreateDirectory(tempDir);
        Directory.CreateDirectory(siblingDir);
        
        try
        {
            var repo = new RepoContext(tempDir);
            var siblingFile = Path.Combine(siblingDir, "file.cs");

            // Act
            var result = repo.Contains(siblingFile);

            // Assert
            Assert.False(result);
        }
        finally
        {
            Directory.Delete(tempDir, true);
            Directory.Delete(siblingDir, true);
        }
    }

    [Fact]
    public void FromArgs_WithReadOnlyFlag_SetsReadOnlyTrueAndRemovesFlag()
    {
        // Arrange
        var args = new[] { "--read-only", "status" };
        
        // Act
        var repo = RepoContext.FromArgs(ref args);
        
        // Assert
        Assert.True(repo.ReadOnly);
        Assert.Equal(new[] { "status" }, args);
    }

    [Fact]
    public void FromArgs_WithReadOnlyFlagAndRepo_SetsBothCorrectly()
    {
        // Arrange
        var tempDir = Path.Combine(Path.GetTempPath(), "repo_test_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempDir);
        try
        {
            var args = new[] { "--repo", tempDir, "--read-only", "build" };
            
            // Act
            var repo = RepoContext.FromArgs(ref args);
            
            // Assert
            Assert.Equal(Path.GetFullPath(tempDir), repo.RepoPath);
            Assert.True(repo.ReadOnly);
            Assert.Equal(new[] { "build" }, args);
        }
        finally
        {
            Directory.Delete(tempDir, true);
        }
    }

    [Fact]
    public void FromArgs_WithoutReadOnlyFlag_ReadOnlyIsFalse()
    {
        // Arrange
        var args = new[] { "status" };
        
        // Act
        var repo = RepoContext.FromArgs(ref args);
        
        // Assert
        Assert.False(repo.ReadOnly);
        Assert.Equal(new[] { "status" }, args);
    }
}