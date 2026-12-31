using System.Diagnostics;
using System.Runtime.InteropServices;

namespace ItsyBIT.Gwt.Beyond;

/// <summary>
/// A copy of the app's repo in a temp folder, where the tool builds and rewrites. The app's own
/// checkout (sources, bin, obj) is never written to.
/// </summary>
public sealed class Workspace : IDisposable
{
    private static readonly string[] Left = ["bin", "obj", "node_modules", ".git", ".claude", ".vs", "TestResults", "nupkg"];

    public string Temp { get; }
    public string Repo { get; }
    public string Project { get; }

    // Ctrl+C and the like end the program without running any finally: the copy goes here instead
    private readonly List<PosixSignalRegistration> _signals = [];
    private readonly Lock _gate = new();
    private Process? _running;
    private volatile bool _stopped;

    public Workspace(string project)
    {
        var root = RootOf(Path.GetDirectoryName(project)!);
        Temp = Directory.CreateTempSubdirectory("gwt-beyond-").FullName;   // readable by this user only
        Repo = Path.Combine(Temp, "repo");
        Project = Path.Combine(Repo, Path.GetRelativePath(root, project));
        foreach (var signal in new[] { PosixSignal.SIGINT, PosixSignal.SIGTERM, PosixSignal.SIGHUP })
            _signals.Add(PosixSignalRegistration.Create(signal, Stop));
        try
        {
            Copy(new DirectoryInfo(root), Repo);
            Directory.CreateDirectory(Path.Combine(Repo, ".git"));   // so specs export paths relative to the copy
        }
        catch { Dispose(); throw; }
    }

    private void Stop(PosixSignalContext context)
    {
        context.Cancel = true;   // this ends the program itself, once the copy is gone
        _stopped = true;
        lock (_gate)
        {
            if (_running is { } process) { Kill(process); process.WaitForExit(5000); }
            // what was still being written when it was stopped can bring a folder back
            for (var i = 0; i < 20 && Directory.Exists(Temp); i++) { Delete(); if (Directory.Exists(Temp)) Thread.Sleep(100); }
            Environment.Exit(130);
        }
    }

    private static void Kill(Process process)
    {
        try { process.Kill(entireProcessTree: true); }
        catch (InvalidOperationException) { /* it had ended */ }
    }

    // The folder holding .git (as the library finds it); without one, the current folder when the
    // project is under it, else the project's parent folder.
    private static string RootOf(string start)
    {
        for (var d = new DirectoryInfo(start); d is not null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, ".git")) || File.Exists(Path.Combine(d.FullName, ".git")))
                return d.FullName;
        var here = Environment.CurrentDirectory;
        var under = start.StartsWith(here + Path.DirectorySeparatorChar, StringComparison.Ordinal);
        return under ? here : Path.GetDirectoryName(start) ?? start;
    }

    private void Copy(DirectoryInfo from, string to)
    {
        if (_stopped) throw new Refusal("stopped");
        Directory.CreateDirectory(to);
        foreach (var file in from.EnumerateFiles())
            if (file.Name != ".git" && file.LinkTarget is null) file.CopyTo(Path.Combine(to, file.Name));
        foreach (var folder in from.EnumerateDirectories())
            if (!Left.Contains(folder.Name) && folder.LinkTarget is null) Copy(folder, Path.Combine(to, folder.Name));
    }

    /// <summary>Runs dotnet in the copy; what it printed and how it ended.</summary>
    public (int Exit, string Output) Dotnet(IEnumerable<string> args, IReadOnlyDictionary<string, string>? environment = null)
    {
        var start = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = Repo,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var a in args) start.ArgumentList.Add(a);
        foreach (var name in new[] { "GWT_EXPORT", "GWT_RUN_PENDING", "GWT_BEYOND_HITS" }) start.Environment.Remove(name);
        start.Environment["DOTNET_CLI_UI_LANGUAGE"] = "en";
        start.Environment["MSBUILDDISABLENODEREUSE"] = "1";   // leave no build server behind
        foreach (var (key, value) in environment ?? new Dictionary<string, string>()) start.Environment[key] = value;

        Process process;
        lock (_gate)
        {
            process = Process.Start(start) ?? throw new Refusal("can't start dotnet");
            _running = process;
        }
        using (process)
        try
        {
            var output = process.StandardOutput.ReadToEndAsync();
            var errors = process.StandardError.ReadToEndAsync();
            process.WaitForExit();
            return (process.ExitCode, output.Result + errors.Result);
        }
        finally
        {
            lock (_gate) _running = null;
            if (!process.HasExited) Kill(process);
        }
    }

    /// <summary>A tool's output without the temp folder's name in it.</summary>
    public string Clean(string output) => output.Replace(Repo + Path.DirectorySeparatorChar, "").Replace(Temp, "…");

    private void Delete()
    {
        try { Directory.Delete(Temp, recursive: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* a temp folder: the system clears it */ }
    }

    public void Dispose()
    {
        foreach (var signal in _signals) signal.Dispose();
        Delete();
    }
}
