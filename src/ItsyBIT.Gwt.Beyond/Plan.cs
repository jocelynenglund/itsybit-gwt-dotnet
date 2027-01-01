using System.Text.Json;

namespace ItsyBIT.Gwt.Beyond;

public sealed record Planned(string? Chapter, string Title);

/// <summary>The scenarios a plan file has: an event-book-model JSON, a GWT export or a build book.</summary>
public static class Plan
{
    private const string RawBook =
        "that is a book's raw event list, not a plan. Export the book as JSON (☰ → Export… → JSON, " +
        "or the agent tool export_file {format: \"model\"}).";

    /// <summary>Every plan's scenarios; one that an earlier file has too (same chapter and title) counts once.</summary>
    public static IReadOnlyList<Planned> Read(IEnumerable<string> files)
    {
        var all = new List<Planned>();
        var had = new HashSet<(string, string)>();
        foreach (var file in files)
        {
            var own = Read(file).Where(s => !had.Contains(Matching.Key(s.Chapter, s.Title))).ToList();
            had.UnionWith(own.Select(s => Matching.Key(s.Chapter, s.Title)));
            all.AddRange(own);
        }
        return all;
    }

    public static IReadOnlyList<Planned> Read(string file)
    {
        string text;
        try { text = File.ReadAllText(file); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new Refusal($"can't read the plan {file}: {e.Message}"); }
        return Parse(text, file);
    }

    public static IReadOnlyList<Planned> Parse(string text, string file)
    {
        JsonDocument document;
        try { document = JsonDocument.Parse(text.TrimStart('\uFEFF'), new JsonDocumentOptions { MaxDepth = 256 }); }
        catch (JsonException e) { throw new Refusal($"can't read the plan {file}: {e.Message}"); }

        using (document)
        {
            var root = document.RootElement;
            var scenarios = new List<Planned>();
            if (Str(root, "format") == "event-book-model")
            {
                foreach (var chapter in Items(root, "chapters"))
                    foreach (var slice in Items(chapter, "slices"))
                        foreach (var scenario in Items(slice, "scenarios"))
                            scenarios.Add(new Planned(Str(chapter, "name"), Str(scenario, "name") ?? ""));
            }
            else
            {
                if (IsRawBook(root) || file.EndsWith(".eventbook", StringComparison.OrdinalIgnoreCase)) throw new Refusal(RawBook);
                Walk(root, scenarios);
            }

            if (scenarios.Count == 0)
                throw new Refusal("no scenarios in the plan: give an event-book-model JSON, a GWT export or a build book.");
            return scenarios;
        }
    }

    private static bool IsRawBook(JsonElement root) =>
        root.ValueKind == JsonValueKind.Array && root.GetArrayLength() > 0 && root.EnumerateArray().All(e =>
            e.ValueKind == JsonValueKind.Object && e.TryGetProperty("type", out _) && e.TryGetProperty("data", out _));

    // A scenario is an object with a title, a given list and a then; anything else is looked into.
    private static void Walk(JsonElement node, List<Planned> found)
    {
        if (node.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in node.EnumerateArray()) Walk(item, found);
        }
        else if (node.ValueKind == JsonValueKind.Object)
        {
            if (Str(node, "title") is { } title
                && node.TryGetProperty("given", out var given) && given.ValueKind == JsonValueKind.Array
                && node.TryGetProperty("then", out var then) && then.ValueKind == JsonValueKind.Object)
                found.Add(new Planned(Str(node, "chapter"), title));
            else
                foreach (var property in node.EnumerateObject()) Walk(property.Value, found);
        }
    }

    private static string? Str(JsonElement o, string name) =>
        o.ValueKind == JsonValueKind.Object && o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static IEnumerable<JsonElement> Items(JsonElement o, string name) =>
        o.ValueKind == JsonValueKind.Object && o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array ? v.EnumerateArray().ToList() : [];
}
