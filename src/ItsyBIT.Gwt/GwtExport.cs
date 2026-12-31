using System.Text.Json;
using System.Text.Json.Nodes;

namespace ItsyBIT.Gwt;

/// <summary>
/// With GWT_EXPORT=&lt;dir&gt;, every passing scenario is written to
/// &lt;dir&gt;/&lt;TestFile&gt;.test.json — one array per test file, in source order, in the shape
/// itsybit-gwt (npm) writes and Event Book imports:
/// <c>[{ chapter, title, given: [{type, data}], when, whenData?, then: {events} | {rejected} | {nothing} | {view, value},
/// spec: {file, line}, slice?: {type, method, file?, line?} }]</c>.
/// Test classes run in parallel, so the file is rewritten whole under one lock after each
/// scenario; a scenario run again (a Theory) replaces its earlier entry with the same title.
/// </summary>
public static class GwtExport
{
    private static readonly object Gate = new();
    private static readonly Dictionary<string, List<(int Line, string Title, JsonObject Entry)>> Files = new();
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    public static string? Directory => Environment.GetEnvironmentVariable("GWT_EXPORT") is { Length: > 0 } d ? d : null;

    internal static void Record(string sourceFile, int line, string title, JsonObject entry)
    {
        var dir = Directory;
        if (dir is null) return;

        var name = Path.GetFileNameWithoutExtension(sourceFile.Replace('\\', '/').Split('/')[^1]);
        if (name.Length == 0) name = "gwt";

        lock (Gate)
        {
            if (!Files.TryGetValue(name, out var entries)) Files[name] = entries = [];
            entries.RemoveAll(e => e.Line == line && e.Title == title);
            entries.Add((line, title, entry));

            var array = new JsonArray(entries.OrderBy(e => e.Line).Select(e => e.Entry.DeepClone()).ToArray());
            System.IO.Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, $"{name}.test.json"), array.ToJsonString(Indented));
        }
    }
}
