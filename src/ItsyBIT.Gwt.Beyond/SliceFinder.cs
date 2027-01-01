using System.Xml;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ItsyBIT.Gwt.Beyond;

/// <summary>A slice method found in the code, whether or not any scenario names it.</summary>
public sealed record FoundSlice(string Type, string Method, string File, int Line);

/// <summary>
/// The slices of the app by their convention: a static <c>Decide</c>, and a static <c>Project</c> that
/// folds a list, in the projects the test project references. Without this a slice that no scenario
/// names would not be known to exist, and --fail-on would pass it.
/// </summary>
public static class SliceFinder
{
    public static List<FoundSlice> Find(string repo, string testProject)
    {
        var found = new List<FoundSlice>();
        foreach (var folder in Referenced(repo, testProject))
            foreach (var file in Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
            {
                var inside = Path.GetRelativePath(folder, file).Split(Path.DirectorySeparatorChar);
                if (inside.Any(p => p is "bin" or "obj") || Path.GetFileName(file) == "__GwtBeyond.g.cs") continue;
                found.AddRange(In(File.ReadAllText(file), Path.GetRelativePath(repo, file).Replace('\\', '/')));
            }
        return found.Distinct().ToList();
    }

    public static IEnumerable<FoundSlice> In(string source, string file)
    {
        if (!source.Contains("Decide") && !source.Contains("Project")) yield break;
        var root = Edits.Parse(source);
        foreach (var method in root.DescendantNodes().OfType<MethodDeclarationSyntax>())
            if (IsSlice(method) && method.Parent is TypeDeclarationSyntax type)
                yield return new FoundSlice(SliceProbes.FullName(type), method.Identifier.Text, file,
                    root.SyntaxTree.GetLineSpan(method.Identifier.Span).StartLinePosition.Line + 1);
    }

    private static bool IsSlice(MethodDeclarationSyntax m)
    {
        if (!m.Modifiers.Any(SyntaxKind.StaticKeyword) || (m.Body is null && m.ExpressionBody is null)) return false;
        return m.Identifier.Text switch
        {
            "Decide" => true,
            // "Project" is an ordinary word too: a view folds a list of events
            "Project" => m.ParameterList.Parameters.FirstOrDefault()?.Type?.ToString() is { } history
                         && (history.Contains('<') || history.Contains("[]")),
            _ => false,
        };
    }

    // The folders of the projects it references, and those they reference; the tests themselves are left out.
    private static IEnumerable<string> Referenced(string repo, string testProject)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal) { testProject };
        var next = new Queue<string>([testProject]);
        while (next.TryDequeue(out var project))
        {
            XDocument xml;
            try { xml = XDocument.Load(project); }
            catch (Exception e) when (e is XmlException or IOException) { continue; }
            foreach (var include in xml.Descendants().Where(e => e.Name.LocalName == "ProjectReference").Select(e => (string?)e.Attribute("Include")).OfType<string>())
            {
                var path = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(project)!, include.Replace('\\', Path.DirectorySeparatorChar)));
                if (path.StartsWith(repo + Path.DirectorySeparatorChar, StringComparison.Ordinal) && File.Exists(path) && seen.Add(path)) next.Enqueue(path);
            }
        }
        return seen.Where(p => p != testProject).Select(p => Path.GetDirectoryName(p)!).Distinct().Order(StringComparer.Ordinal);
    }
}
