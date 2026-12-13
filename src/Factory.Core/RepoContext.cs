namespace Factory.Core;

using System.IO;

/// <summary>
/// Context for the repository path, resolved from command line arguments.
/// </summary>
public sealed record RepoContext(string RepoPath)
{
    /// <summary>
    /// Parses --repo &lt;path&gt; from args, removes it from the array, and returns a RepoContext.
    /// If --repo is not provided, uses the current directory.
    /// Throws ArgumentException if the specified directory does not exist.
    /// </summary>
    public static RepoContext FromArgs(ref string[] args)
    {
        string repoPath = Directory.GetCurrentDirectory();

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

        return new RepoContext(repoPath);
    }
}