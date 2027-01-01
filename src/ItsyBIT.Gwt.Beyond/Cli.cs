namespace ItsyBIT.Gwt.Beyond;

/// <summary>The tool can't answer: wrong input, or tests that can't run. Exit 2, no list.</summary>
public sealed class Refusal(string message) : Exception(message);

public sealed record Options(IReadOnlyList<string> Plans, string Project, bool Json, bool All, string? FailOn = null);

public static class Cli
{
    public const string Usage = "usage: gwt-beyond --plan <file>... --project <test csproj> [--json] [--all] [--fail-on refusals|all]";

    /// <summary>0 = a report, 1 = one that --fail-on stops the build for, 2 = wrong input or tests that can't run.</summary>
    public static int Run(string[] args, TextWriter output, TextWriter error, bool outputColour = false, bool errorColour = false)
    {
        try
        {
            if (args.Any(a => a is "--help" or "-h")) { output.WriteLine(Usage); return 0; }
            var options = Parse(args);
            var result = Beyond.Run(options);
            output.Write(options.Json ? result.Report.ToJson() : result.Report.ToText(options.All, result.NoSlice, options.FailOn, outputColour));
            foreach (var note in result.Notes) error.WriteLine($"gwt-beyond: {note}");
            if (result.Report.Blocked(options.FailOn) is not { } why) return 0;
            error.WriteLine(Report.Red($"✖ gwt-beyond: {why}", errorColour));
            return 1;
        }
        catch (Refusal refusal)
        {
            error.WriteLine($"gwt-beyond: {refusal.Message}");
            return 2;
        }
        catch (Exception e)
        {
            error.WriteLine($"gwt-beyond: {e}");
            return 2;
        }
    }

    public static Options Parse(string[] args)
    {
        var plans = new List<string>();
        string? project = null, failOn = null;
        bool json = false, all = false;
        for (var i = 0; i < args.Length; i++)
        {
            string Value() => ++i < args.Length ? args[i] : throw new Refusal($"{args[i - 1]} needs a value\n{Usage}");
            switch (args[i])
            {
                case "--plan": plans.Add(Value()); break;
                case "--project": project = Value(); break;
                case "--json": json = true; break;
                case "--all": all = true; break;
                case "--fail-on": failOn = Value(); break;
                default: throw new Refusal($"unknown argument: {args[i]}\n{Usage}");
            }
        }
        if (failOn is not (null or "refusals" or "all")) throw new Refusal($"--fail-on is refusals or all, not \"{failOn}\"\n{Usage}");
        if (plans.Count == 0) throw new Refusal($"no --plan file\n{Usage}");
        if (project is null) throw new Refusal($"no --project test csproj\n{Usage}");
        if (!File.Exists(project)) throw new Refusal($"no such project: {project}");
        return new Options(plans, Path.GetFullPath(project), json, all, failOn);
    }
}
