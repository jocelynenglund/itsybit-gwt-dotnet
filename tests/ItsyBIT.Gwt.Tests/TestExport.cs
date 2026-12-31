using System.Runtime.CompilerServices;

namespace ItsyBIT.Gwt.Tests;

/// <summary>Turns GWT_EXPORT on for the whole run (into a fresh temp dir unless already set), so every scenario exports.</summary>
internal static class TestExport
{
    public static string Directory { get; private set; } = "";

    [ModuleInitializer]
    internal static void Init()
    {
        var dir = Environment.GetEnvironmentVariable("GWT_EXPORT");
        if (string.IsNullOrEmpty(dir))
        {
            dir = Path.Combine(Path.GetTempPath(), "itsybit-gwt-tests-" + Guid.NewGuid().ToString("N"));
            Environment.SetEnvironmentVariable("GWT_EXPORT", dir);
        }
        Directory = dir;
    }
}
