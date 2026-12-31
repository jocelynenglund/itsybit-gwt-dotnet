using System.Collections.Concurrent;
using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;

namespace ItsyBIT.Gwt;

/// <summary>A slice method a scenario exercises, and where its code is (when the PDB says).</summary>
internal sealed record SliceSource(string Type, string Method, string? File, int? Line)
{
    public JsonObject ToJson()
    {
        var o = new JsonObject { ["type"] = Type, ["method"] = Method };
        if (File is not null) o["file"] = File;
        if (Line is not null) o["line"] = Line;
        return o;
    }
}

/// <summary>
/// Where an exported scenario comes from: the spec's file (repo-relative) and the slice method the
/// When / ThenView delegate really calls, found by reading the delegate's IL, with its file and line
/// from the slice assembly's portable PDB. Only used when GWT_EXPORT is set. Never throws.
/// </summary>
internal static class GwtSource
{
    private static readonly ConcurrentDictionary<string, string?> RepoRoots = new();
    private static readonly ConcurrentDictionary<(MethodInfo, string, string), SliceSource?> Slices = new();
    private static readonly ConcurrentDictionary<Assembly, Lazy<PdbReader?>> Pdbs = new();
    private static readonly Assembly Self = typeof(GwtSource).Assembly;
    private static readonly Assembly DecisionsAssembly = typeof(ItsyBIT.Decisions.Decision).Assembly;

    // ── paths ────────────────────────────────────────────────────────────────

    /// <summary>
    /// The path relative to its repo root (the first folder up holding <c>.git</c>, a folder or a
    /// worktree's file), with forward slashes. A deterministic <c>/_/…</c> path loses its prefix.
    /// No root: the path as given.
    /// </summary>
    public static string RepoRelative(string path)
    {
        if (string.IsNullOrEmpty(path)) return path;
        var slashed = path.Replace('\\', '/');
        if (slashed.StartsWith("/_/")) return slashed[3..];
        try
        {
            var dir = Path.GetDirectoryName(path);
            if (dir is null) return slashed;
            var root = RepoRoots.GetOrAdd(dir, FindRoot);
            if (root is null) return slashed;
            return Path.GetRelativePath(root, path).Replace('\\', '/');
        }
        catch
        {
            return slashed;
        }
    }

    private static string? FindRoot(string dir)
    {
        try
        {
            for (var d = new DirectoryInfo(dir); d is not null; d = d.Parent)
            {
                var git = Path.Combine(d.FullName, ".git");
                if (System.IO.Directory.Exists(git) || File.Exists(git)) return d.FullName;
            }
        }
        catch
        {
            // unreadable folder: no root
        }
        return null;
    }

    // ── the slice ────────────────────────────────────────────────────────────

    /// <summary>An explicit <c>.Slice(type, method)</c>: the named method's location if it exists.</summary>
    public static SliceSource Explicit(Type type, string method)
    {
        MethodInfo? found = null;
        try
        {
            found = type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static |
                                    BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Where(m => m.Name == method)
                .OrderBy(m => m.MetadataToken)
                .FirstOrDefault();
        }
        catch
        {
            // fall through: type + method only
        }
        return found is not null ? Describe(found) : new SliceSource(type.FullName ?? type.Name, method, null, null);
    }

    /// <summary>
    /// The slice method <paramref name="act"/> calls, preferring one named <paramref name="preferred"/>.
    /// <paramref name="specFile"/> (the spec's CallerFilePath) tells a helper written in the spec
    /// file, passed as a method group, from a slice passed directly.
    /// </summary>
    public static SliceSource? Detect(Delegate? act, string preferred, string specFile)
    {
        if (act is null) return null;
        try
        {
            return Slices.GetOrAdd((act.Method, preferred, specFile), k => Find(k.Item1, k.Item2, k.Item3));
        }
        catch
        {
            return null;
        }
    }

    private static SliceSource? Find(MethodInfo lambda, string preferred, string specFile)
    {
        try
        {
            // A method group (Slice.Decide passed directly) is its own slice, unless it is a helper
            // in the spec itself (static Decision Claim(h, c) => ClaimChoreSlice.Decide(h, c, Today)).
            var helper = IsCompilerGenerated(lambda) || IsLibrary(lambda) || InFile(lambda, specFile);
            if (!helper) return Describe(lambda);

            var first = Calls(lambda).ToList();
            var pick = Pick(first, lambda, preferred);
            if (pick is null)
            {
                // Nested lambdas, local functions and the spec's own helpers: follow them one level.
                var nested = first.Where(m => IsCompilerGenerated(m) || IsOwn(m, lambda)).SelectMany(Calls).ToList();
                pick = Pick(nested, lambda, preferred);
            }
            return pick is null ? null : Describe(pick);
        }
        catch
        {
            return null;
        }
    }

    private static MethodInfo? Pick(List<MethodInfo> calls, MethodInfo lambda, string preferred)
    {
        var candidates = calls.Where(m => !IsCompilerGenerated(m) && !IsExcluded(m, lambda)).ToList();
        return candidates.FirstOrDefault(m => m.Name == preferred)
               ?? candidates.FirstOrDefault(m => !m.IsSpecialName)
               ?? candidates.FirstOrDefault();
    }

    /// <summary>Not a slice: the test's own type (and the types it is nested in), or a library.</summary>
    private static bool IsExcluded(MethodInfo m, MethodInfo lambda) => IsLibrary(m) || IsOwn(m, lambda);

    /// <summary>The runtime, this package, ItsyBIT.Decisions.</summary>
    private static bool IsLibrary(MethodInfo m)
    {
        var type = m.DeclaringType;
        if (type is null) return true;
        if (type.Assembly == Self || type.Assembly == DecisionsAssembly) return true;
        var ns = type.Namespace ?? "";
        if (ns == "System" || ns.StartsWith("System.") || ns == "Microsoft" || ns.StartsWith("Microsoft.")) return true;
        var asm = type.Assembly.GetName().Name ?? "";
        return asm.StartsWith("System") || asm == "mscorlib" || asm == "netstandard";
    }

    /// <summary>Declared in the lambda's type or a type it is nested in: the spec class itself.</summary>
    private static bool IsOwn(MethodInfo m, MethodInfo lambda)
    {
        var type = m.DeclaringType;
        if (type is null) return false;
        for (var owner = lambda.DeclaringType; owner is not null; owner = owner.DeclaringType)
            if (Same(owner, type)) return true;
        return false;
    }

    private static bool InFile(MethodInfo m, string file)
    {
        if (string.IsNullOrEmpty(file)) return false;
        var at = Locate(m);
        return at is not null && at.Value.Document.Replace('\\', '/') == file.Replace('\\', '/');
    }

    private static bool Same(Type a, Type b) =>
        a == b || (a.IsGenericType && b.IsGenericType && a.GetGenericTypeDefinition() == b.GetGenericTypeDefinition());

    private static bool IsCompilerGenerated(MethodInfo m)
    {
        if (m.Name.StartsWith('<') || m.IsDefined(typeof(CompilerGeneratedAttribute), false)) return true;
        for (var t = m.DeclaringType; t is not null; t = t.DeclaringType)
            if (t.Name.StartsWith('<') || t.IsDefined(typeof(CompilerGeneratedAttribute), false)) return true;
        return false;
    }

    // ── IL ───────────────────────────────────────────────────────────────────

    private static readonly OpCode?[] OneByte = new OpCode?[0x100];
    private static readonly OpCode?[] TwoByte = new OpCode?[0x100];

    static GwtSource()
    {
        foreach (var f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
        {
            if (f.GetValue(null) is not OpCode op) continue;
            var v = (ushort)op.Value;
            if (op.Size == 1) OneByte[v] = op;
            else if ((v & 0xFF00) == 0xFE00) TwoByte[v & 0xFF] = op;
        }
    }

    /// <summary>The methods <paramref name="method"/> calls (call / callvirt) or takes the address of (ldftn), in IL order.</summary>
    private static IEnumerable<MethodInfo> Calls(MethodInfo method)
    {
        byte[]? il;
        try { il = method.GetMethodBody()?.GetILAsByteArray(); }
        catch { il = null; }
        if (il is null) yield break;

        var typeArgs = method.DeclaringType is { IsGenericType: true } t ? t.GetGenericArguments() : null;
        var methodArgs = method.IsGenericMethod ? method.GetGenericArguments() : null;

        var i = 0;
        while (i < il.Length)
        {
            OpCode? known;
            if (il[i] == 0xFE)
            {
                if (i + 1 >= il.Length) yield break;
                known = TwoByte[il[i + 1]];
                i += 2;
            }
            else
            {
                known = OneByte[il[i]];
                i += 1;
            }
            if (known is not { } op) yield break;   // unknown opcode: stop rather than misread

            if (op.OperandType == OperandType.InlineMethod && i + 4 <= il.Length
                && (op == OpCodes.Call || op == OpCodes.Callvirt || op == OpCodes.Ldftn))
            {
                var token = BitConverter.ToInt32(il, i);
                MethodInfo? target = null;
                try { target = method.Module.ResolveMethod(token, typeArgs, methodArgs) as MethodInfo; }
                catch { /* unresolvable token */ }
                if (target is not null) yield return target;
            }

            i += OperandSize(op, il, i);
        }
    }

    private static int OperandSize(OpCode op, byte[] il, int at) => op.OperandType switch
    {
        OperandType.InlineNone => 0,
        OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
        OperandType.InlineVar => 2,
        OperandType.InlineI8 or OperandType.InlineR => 8,
        OperandType.InlineSwitch => at + 4 <= il.Length ? 4 + 4 * BitConverter.ToInt32(il, at) : il.Length,
        _ => 4,
    };

    // ── PDB ──────────────────────────────────────────────────────────────────

    private static SliceSource Describe(MethodInfo m)
    {
        var type = m.DeclaringType!;
        var name = (type.IsGenericType ? type.GetGenericTypeDefinition() : type).FullName ?? type.Name;
        var at = Locate(m);
        return new SliceSource(name, m.Name, at is { } a ? RepoRelative(a.Document) : null, at?.Line);
    }

    /// <summary>The method's first source line, from its assembly's portable PDB; null without one.</summary>
    private static (string Document, int Line)? Locate(MethodInfo m)
    {
        try
        {
            var assembly = m.Module.Assembly;
            var pdb = Pdbs.GetOrAdd(assembly, a => new Lazy<PdbReader?>(() => PdbReader.Open(a))).Value;
            return pdb?.Locate(m.MetadataToken);
        }
        catch
        {
            return null;   // no PDB: type + method only
        }
    }

    private sealed class PdbReader(MetadataReaderProvider provider)
    {
        private readonly MetadataReader _reader = provider.GetMetadataReader();
        private readonly object _gate = new();

        public static PdbReader? Open(Assembly assembly)
        {
            try
            {
                var location = assembly.Location;
                if (string.IsNullOrEmpty(location) || !File.Exists(location)) return null;
                using var pe = new PEReader(new MemoryStream(File.ReadAllBytes(location)));
                // Embedded PDB, or <assembly>.pdb next to it (or where its debug directory says).
                if (pe.TryOpenAssociatedPortablePdb(location,
                        path => File.Exists(path) ? new MemoryStream(File.ReadAllBytes(path)) : null,
                        out var provider, out _) && provider is not null)
                    return new PdbReader(provider);
                var beside = Path.ChangeExtension(location, ".pdb");
                if (File.Exists(beside))
                    return new PdbReader(MetadataReaderProvider.FromPortablePdbStream(new MemoryStream(File.ReadAllBytes(beside))));
            }
            catch
            {
                // a Windows PDB or an unreadable file: no source
            }
            return null;
        }

        public (string Document, int Line)? Locate(int metadataToken)
        {
            lock (_gate)
            {
                var handle = MetadataTokens.MethodDefinitionHandle(metadataToken & 0x00FFFFFF);
                var info = _reader.GetMethodDebugInformation(handle);
                foreach (var sp in info.GetSequencePoints())
                {
                    if (sp.IsHidden) continue;
                    var doc = _reader.GetDocument(sp.Document);
                    return (_reader.GetString(doc.Name), sp.StartLine);
                }
                return null;
            }
        }
    }
}
