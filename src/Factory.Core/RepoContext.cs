namespace Factory.Core;

using System.IO;

/// <summary>
/// Context for the repository path, resolved from command line arguments.
/// </summary>
public sealed record RepoContext(string RepoPath, bool ReadOnly = false)
{
    /// <summary>
    /// Parses --repo &lt;path&gt; and --read-only from args, removes them from the array, and returns a RepoContext.
    /// If --repo is not provided, uses the current directory.
    /// Throws ArgumentException if the specified directory does not exist.
    /// </summary>
    public static RepoContext FromArgs(ref string[] args)
    {
        string repoPath = Directory.GetCurrentDirectory();
        bool readOnly = false;

        // First pass: detect and remove --read-only
        for (int i = 0; i < args.Length; i++)
        {
            if (string.Equals(args[i], "--read-only", StringComparison.OrdinalIgnoreCase))
            {
                readOnly = true;
                var newArgs = new string[args.Length - 1];
                Array.Copy(args, 0, newArgs, 0, i);
                Array.Copy(args, i + 1, newArgs, i, args.Length - i - 1);
                args = newArgs;
                break;
            }
        }

        // Second pass: detect and remove --repo
        for (int i = 0; i < args.Length; i++)
        {
            if (string.Equals(args[i], "--repo", StringComparison.OrdinalIgnoreCase))
            {
                if (i + 1 >= args.Length || args[i + 1].StartsWith("--"))
                {
                    throw new ArgumentException("--repo requires a path argument");
                }

                repoPath = args[i + 1];

                // Remove --repo and its argument from args
                var newArgs = new string[args.Length - 2];
                Array.Copy(args, 0, newArgs, 0, i);
                Array.Copy(args, i + 2, newArgs, i, args.Length - i - 2);
                args = newArgs;
                break;
            }
        }

        repoPath = Path.GetFullPath(repoPath);

        if (!Directory.Exists(repoPath))
        {
            throw new ArgumentException($"Repository directory does not exist: {repoPath}");
        }

        return new RepoContext(repoPath, readOnly);
    }

    /// <summary>
    /// Checks if the given path is within the repository folder.
    /// Resolves the path relative to RepoPath and returns true only if it's RepoPath itself
    /// or starts with RepoPath + Path.DirectorySeparatorChar (case-insensitive comparison).
    /// </summary>
    /// <param name="path">Relative or absolute path to check.</param>
    /// <returns>True if the path is within the repository folder, false otherwise.</returns>
    public bool Contains(string path)
    {
        var fullPath = Path.GetFullPath(Path.Combine(RepoPath, path));
        var repoFull = Path.GetFullPath(RepoPath);
        
        if (string.Equals(fullPath, repoFull, StringComparison.OrdinalIgnoreCase))
            return true;

        var prefix = repoFull + Path.DirectorySeparatorChar;
        return fullPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }
}