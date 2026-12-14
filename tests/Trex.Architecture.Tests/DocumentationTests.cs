using System.Text.RegularExpressions;

namespace Trex.Architecture.Tests;

/// <summary>
/// Repository documentation invariants (M13, #259): required open-source and wiki
/// files exist, and every relative Markdown link in the root docs and `docs/`
/// resolves to an existing file or directory. External URLs are skipped so the
/// check stays deterministic and offline.
/// </summary>
public sealed partial class DocumentationTests
{
    private static readonly string[] RequiredFiles =
    [
        "README.md",
        "LICENSE",
        "CONTRIBUTING.md",
        "SECURITY.md",
        "CODE_OF_CONDUCT.md",
        "SUPPORT.md",
        "CHANGELOG.md",
        ".github/PULL_REQUEST_TEMPLATE.md",
        "docs/README.md",
        "docs/testing-playwright.md",
        "docs/wiki/Home.md",
        "docs/wiki/_Sidebar.md",
        "docs/wiki/Getting-Started.md",
        "docs/wiki/Configuration-and-Deployment.md",
        "docs/wiki/Engagement-Lifecycle-and-RoE.md",
        "docs/wiki/Analyst-Workflow-Guide.md",
        "docs/wiki/System-Administration.md",
        "docs/wiki/MCP-Agent-Integration.md"
    ];

    private static readonly string[] RootMarkdownFiles =
    [
        "README.md",
        "CONTRIBUTING.md",
        "SECURITY.md",
        "SUPPORT.md",
        "CHANGELOG.md"
    ];

    [Fact]
    public void Required_open_source_and_wiki_files_exist()
    {
        var root = FindRepositoryRoot();

        var missing = RequiredFiles
            .Where(path => !File.Exists(Path.Combine(root, path)))
            .ToArray();

        Assert.True(
            missing.Length == 0,
            "Required documentation files are missing: " + string.Join(", ", missing));
    }

    [Fact]
    public void Markdown_relative_links_resolve_to_existing_targets()
    {
        var root = FindRepositoryRoot();
        var failures = new List<string>();

        foreach (var sourceFile in EnumerateMarkdownFiles(root))
        {
            foreach (var target in ExtractRelativeLinkTargets(sourceFile))
            {
                var resolved = Path.GetFullPath(
                    Path.Combine(Path.GetDirectoryName(sourceFile)!, target));
                if (!File.Exists(resolved) && !Directory.Exists(resolved))
                {
                    failures.Add($"{RelativeForDisplay(root, sourceFile)} -> {target}");
                }
            }
        }

        Assert.True(
            failures.Count == 0,
            "Broken relative Markdown links:\n" + string.Join("\n", failures));
    }

    private static List<string> EnumerateMarkdownFiles(string root)
    {
        var files = new List<string>();
        foreach (var relative in RootMarkdownFiles)
        {
            files.Add(Path.Combine(root, relative));
        }

        var docsDirectory = Path.Combine(root, "docs");
        foreach (var path in Directory.EnumerateFiles(
                     docsDirectory, "*.md", SearchOption.AllDirectories))
        {
            var segments = Path.GetRelativePath(docsDirectory, path)
                .Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (segments.Any(segment => segment is "bin" or "obj" or "node_modules"))
            {
                continue;
            }

            files.Add(path);
        }

        return files;
    }

    private static List<string> ExtractRelativeLinkTargets(string sourceFile)
    {
        var targets = new List<string>();
        var inFence = false;
        foreach (var line in File.ReadLines(sourceFile))
        {
            if (line.TrimStart().StartsWith("```", StringComparison.Ordinal))
            {
                inFence = !inFence;
                continue;
            }

            if (inFence)
            {
                continue;
            }

            foreach (Match match in MarkdownLinkPattern().Matches(line))
            {
                var target = match.Groups[1].Value.Trim();
                if (target.Length == 0 || target.StartsWith('#'))
                {
                    continue;
                }

                if (ExternalSchemePattern().IsMatch(target))
                {
                    continue;
                }

                var pathPart = target.Split('#')[0];
                if (pathPart.Length == 0)
                {
                    continue;
                }

                targets.Add(Uri.UnescapeDataString(pathPart));
            }
        }

        return targets;
    }

    private static string RelativeForDisplay(string root, string path) =>
        Path.GetRelativePath(root, path).Replace('\\', '/');

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Trex.sln")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException("Repository root was not found.");
    }

    [GeneratedRegex(@"\[[^\]]*\]\(([^)]+)\)")]
    private static partial Regex MarkdownLinkPattern();

    [GeneratedRegex(@"^[a-zA-Z][a-zA-Z0-9+.-]*:")]
    private static partial Regex ExternalSchemePattern();
}