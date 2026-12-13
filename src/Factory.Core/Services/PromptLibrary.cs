namespace Factory.Core.Services;

using System.IO;

/// <summary>
/// Loads prompt files from a root directory.
/// </summary>
public sealed class PromptLibrary
{
    /// <summary>
    /// Gets the root directory containing prompt files.
    /// </summary>
    public string Root { get; }

    /// <summary>
    /// Initializes a new instance of the <see cref="PromptLibrary"/> class.
    /// </summary>
    /// <param name="promptsRoot">The root directory containing prompt files.</param>
    public PromptLibrary(string promptsRoot)
    {
        Root = promptsRoot;
    }

    /// <summary>
    /// Loads the content of a prompt file.
    /// </summary>
    /// <param name="relativePath">The relative path of the prompt file from the root directory.</param>
    /// <returns>The file content, or empty string if the file does not exist.</returns>
    public string Load(string relativePath)
    {
        var fullPath = Path.Combine(Root, relativePath);
        if (!File.Exists(fullPath))
        {
            return "";
        }

        return File.ReadAllText(fullPath);
    }

    /// <summary>
    /// Finds the prompts root directory by walking up from <paramref name="startDir"/>
    /// until a directory containing Factory.sln is found.
    /// </summary>
    /// <param name="startDir">The directory to start searching from.</param>
    /// <returns>The prompts directory path (Factory.sln directory + "prompts"), or startDir + "prompts" if no Factory.sln is found.</returns>
    public static string FindRoot(string startDir)
    {
        var current = new DirectoryInfo(startDir);
        while (current != null)
        {
            var slnPath = Path.Combine(current.FullName, "Factory.sln");
            if (File.Exists(slnPath))
            {
                return Path.Combine(current.FullName, "prompts");
            }
            current = current.Parent;
        }

        return Path.Combine(startDir, "prompts");
    }
}