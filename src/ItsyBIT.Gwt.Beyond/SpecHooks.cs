using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ItsyBIT.Gwt.Beyond;

/// <summary>A replacement in a file's text. It never adds a line, so every line number stays.</summary>
public sealed record Edit(int Start, int Length, string Text, int Order = 0);

public static class Edits
{
    public static string Apply(string source, IEnumerable<Edit> edits)
    {
        var text = new System.Text.StringBuilder();
        var at = 0;
        foreach (var edit in edits.OrderBy(e => e.Start).ThenBy(e => e.Order))
        {
            text.Append(source, at, edit.Start - at).Append(edit.Text);
            at = edit.Start + edit.Length;
        }
        return text.Append(source, at, source.Length - at).ToString();
    }

    public static CompilationUnitSyntax Parse(string source) =>
        CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.Preview)).GetCompilationUnitRoot();
}

/// <summary>
/// Wraps every <c>….Scenario(…)</c> in a spec, so the probes know which scenario is running. The
/// library needs no change: the wrapper reads the scenario's chapter and title off the object.
/// </summary>
public static class SpecHooks
{
    public static List<Edit> Find(string source, string hooks)
    {
        var edits = new List<Edit>();
        foreach (var call in Edits.Parse(source).DescendantNodes().OfType<InvocationExpressionSyntax>())
        {
            var name = call.Expression switch
            {
                MemberAccessExpressionSyntax m => m.Name.Identifier.Text,
                IdentifierNameSyntax i => i.Identifier.Text,
                _ => null,
            };
            if (name != "Scenario" || call.ArgumentList.Arguments.Count == 0 || call.Parent is ExpressionStatementSyntax) continue;
            // outer calls open first and close last
            edits.Add(new Edit(call.SpanStart, 0, $"global::{hooks}.Probe.At(", -call.Span.Length));
            edits.Add(new Edit(call.Span.End, 0, ")", int.MinValue / 2 + call.Span.Length));
        }
        return edits;
    }

    /// <summary>The code added to each project that gets hooks or probes.</summary>
    public static string Helper(string hooks) => $$"""
        // added by gwt-beyond, in its own copy of the repo
        #nullable disable
        namespace {{hooks}}
        {
            internal static class Probe
            {
                private static readonly System.Collections.Generic.HashSet<string> Seen = new System.Collections.Generic.HashSet<string>();

                public static bool H(int id)
                {
                    if (System.AppContext.GetData("gwt-beyond.scenario") is string[] s)
                        Write("h", s[0], s[1], id.ToString(System.Globalization.CultureInfo.InvariantCulture));
                    return true;
                }

                public static T At<T>(T scenario)
                {
                    var type = scenario?.GetType();
                    if (type == null || type.Name != "Scenario`2") return scenario;
                    var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                    var chapter = type.GetField("_chapter", flags)?.GetValue(scenario) as string;
                    var title = type.GetField("_title", flags)?.GetValue(scenario) as string;
                    if (title == null) return scenario;
                    System.AppContext.SetData("gwt-beyond.scenario", new[] { chapter, title });
                    Write("s", chapter, title, Test());
                    return scenario;
                }

                // The test method that is running, for the filter of the second run.
                private static string Test()
                {
                    foreach (var frame in new System.Diagnostics.StackTrace().GetFrames())
                    {
                        var method = frame.GetMethod();
                        var type = method?.DeclaringType;
                        if (type == null) continue;
                        var name = method.Name;
                        // async methods and lambdas: <Name>d__1.MoveNext, <Name>b__0
                        var generated = type.Name.StartsWith("<") ? type.Name : name;
                        if (generated.StartsWith("<") && generated.IndexOf('>') > 1) name = generated.Substring(1, generated.IndexOf('>') - 1);
                        while (type.Name.StartsWith("<") && type.DeclaringType != null) type = type.DeclaringType;
                        foreach (var candidate in type.GetMethods(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static
                                     | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic))
                            if (candidate.Name == name && IsTest(candidate))
                                return type.FullName + "." + name;
                    }
                    return "";
                }

                private static bool IsTest(System.Reflection.MethodInfo method)
                {
                    foreach (var attribute in method.GetCustomAttributesData())
                        for (var t = attribute.AttributeType; t != null; t = t.BaseType)
                            if (t.Name == "FactAttribute" || t.Name == "TestAttribute" || t.Name == "TestMethodAttribute" || t.Name == "TestCaseAttribute")
                                return true;
                    return false;
                }

                private static void Write(params string[] record)
                {
                    var file = System.Environment.GetEnvironmentVariable("GWT_BEYOND_HITS");
                    if (string.IsNullOrEmpty(file)) return;
                    var line = System.Text.Json.JsonSerializer.Serialize(record);
                    lock (string.Intern("gwt-beyond.hits"))
                    {
                        if (Seen.Add(line)) System.IO.File.AppendAllText(file, line + "\n");
                    }
                }
            }
        }
        """;
}
