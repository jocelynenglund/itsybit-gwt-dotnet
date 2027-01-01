using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ItsyBIT.Gwt.Beyond;

/// <summary>How a probe is written: around a value, as a statement in a block body, or not at all.</summary>
public enum ProbeMode { Value, Block, None }

/// <summary>A piece of a slice file that either runs or doesn't: a statement, an arm, a right-hand side, a body.</summary>
public sealed class Probe
{
    public required int Id;
    public required SyntaxNode Node;
    public required bool IsStatement;
    public required string Code;
    public required int Line;
    public bool Small;
    public bool Noise;
    public ProbeMode Mode;
    /// <summary>For statements: the block or switch section they are siblings in, and where.</summary>
    public SyntaxNode? Group;
    public int Index;
}

/// <summary>
/// The probes of one slice file, found in its syntax. Coverage tools can't say which side of a
/// <c>?:</c>, <c>??</c> or <c>||</c> never ran, so the tool puts its own in a copy of the file.
/// </summary>
public sealed partial class SliceProbes
{
    public string Source { get; }
    public CompilationUnitSyntax Root { get; }
    public List<Probe> Probes { get; } = [];

    public SliceProbes(string source, ref int nextId)
    {
        Source = source;
        Root = Edits.Parse(source);
        foreach (var node in Root.DescendantNodes()) Visit(node, ref nextId);
    }

    public int LineOf(int position) => Root.SyntaxTree.GetLineSpan(new Microsoft.CodeAnalysis.Text.TextSpan(position, 0)).StartLinePosition.Line + 1;

    private void Visit(SyntaxNode node, ref int id)
    {
        switch (node)
        {
            case BlockSyntax block:
                Statements(block, block.Statements, ref id);
                break;
            case SwitchSectionSyntax section:
                Statements(section, section.Statements, ref id);
                break;
            case IfStatementSyntax i: Embedded(i.Statement, ref id); break;
            case ElseClauseSyntax e: Embedded(e.Statement, ref id); break;
            case WhileStatementSyntax w: Embedded(w.Statement, ref id); break;
            case ForStatementSyntax f: Embedded(f.Statement, ref id); break;
            case CommonForEachStatementSyntax f: Embedded(f.Statement, ref id); break;
            case DoStatementSyntax d: Embedded(d.Statement, ref id); break;
            case ConditionalExpressionSyntax c:
                Arm(c.WhenTrue, "? ", ref id);
                Arm(c.WhenFalse, ": ", ref id);
                break;
            case SwitchExpressionArmSyntax a:
                Expression(a.Expression, a.ToString(), a.SpanStart, a.Pattern is DiscardPatternSyntax && IsTrivial(a.Expression), ref id);
                break;
            case BinaryExpressionSyntax b when b.Kind() is SyntaxKind.CoalesceExpression or SyntaxKind.LogicalAndExpression or SyntaxKind.LogicalOrExpression:
                Arm(b.Right, b.OperatorToken.Text + " ", ref id);
                break;
            case AssignmentExpressionSyntax a when a.IsKind(SyntaxKind.CoalesceAssignmentExpression):
                Arm(a.Right, "??= ", ref id);
                break;
            case LambdaExpressionSyntax { ExpressionBody: { } body } lambda:
                Expression(body, lambda.ToString(), lambda.SpanStart, false, ref id);
                break;
            case ArrowExpressionClauseSyntax arrow when arrow.Parent is { } member:
                var start = member is MemberDeclarationSyntax { AttributeLists.Count: > 0 } m ? m.AttributeLists.Last().GetLastToken().GetNextToken().SpanStart : member.SpanStart;
                Expression(arrow.Expression, Source[start..member.Span.End], start, false, ref id, IsVoid(member) ? ProbeMode.Block : ProbeMode.Value);
                break;
        }
    }

    private void Statements(SyntaxNode group, SyntaxList<StatementSyntax> statements, ref int id)
    {
        for (var i = 0; i < statements.Count; i++)
        {
            var s = statements[i];
            if (s is LocalFunctionStatementSyntax or EmptyStatementSyntax) continue;   // declaring runs nothing
            Probes.Add(new Probe { Id = id++, Node = s, IsStatement = true, Code = FirstLine(s), Line = LineOf(s.SpanStart), Noise = IsNoise(s), Group = group, Index = i });
        }
    }

    private void Embedded(StatementSyntax statement, ref int id)
    {
        if (statement is BlockSyntax) return;
        Probes.Add(new Probe { Id = id++, Node = statement, IsStatement = true, Code = FirstLine(statement), Line = LineOf(statement.SpanStart), Noise = IsNoise(statement) });
    }

    private void Arm(ExpressionSyntax arm, string mark, ref int id) =>
        Expression(arm, mark + arm, arm.SpanStart, IsTrivial(arm), ref id);

    private void Expression(ExpressionSyntax expression, string code, int at, bool small, ref int id, ProbeMode mode = ProbeMode.Value)
    {
        if (expression is RefExpressionSyntax || !InCode(expression)) return;
        Probes.Add(new Probe { Id = id++, Node = expression, IsStatement = false, Code = code, Line = LineOf(at), Small = small, Mode = mode });
    }

    // Not in a constant: attributes, parameter defaults, initializers of fields and properties, const locals.
    private static bool InCode(SyntaxNode node)
    {
        for (var n = node.Parent; n is not null; n = n.Parent)
        {
            if (n is LambdaExpressionSyntax or BlockSyntax or ArrowExpressionClauseSyntax)
                return !node.Ancestors().OfType<LocalDeclarationStatementSyntax>().Any(l => l.IsConst);
            if (n is AttributeSyntax or ParameterSyntax or FieldDeclarationSyntax or PropertyDeclarationSyntax or EnumMemberDeclarationSyntax) return false;
        }
        return true;
    }

    private static bool IsVoid(SyntaxNode member) => member switch
    {
        MethodDeclarationSyntax m => m.ReturnType.ToString() == "void",
        LocalFunctionStatementSyntax f => f.ReturnType.ToString() == "void",
        ConstructorDeclarationSyntax or DestructorDeclarationSyntax => true,
        AccessorDeclarationSyntax a => !a.IsKind(SyntaxKind.GetAccessorDeclaration),
        _ => false,
    };

    private static bool IsNoise(StatementSyntax s) => s switch
    {
        BreakStatementSyntax or ContinueStatementSyntax or EmptyStatementSyntax => true,
        ReturnStatementSyntax r => r.Expression is null,
        YieldStatementSyntax y => y.IsKind(SyntaxKind.YieldBreakStatement),
        BlockSyntax b => b.Statements.All(IsNoise),
        _ => false,
    };

    // ?? null, : 0 and their like.
    private static bool IsTrivial(ExpressionSyntax e) => e switch
    {
        LiteralExpressionSyntax l => !l.IsKind(SyntaxKind.StringLiteralExpression) || l.Token.ValueText.Length == 0,
        DefaultExpressionSyntax => true,
        PrefixUnaryExpressionSyntax u => u.Operand is LiteralExpressionSyntax,
        CollectionExpressionSyntax c => c.Elements.Count == 0,
        ImplicitObjectCreationExpressionSyntax n => n.ArgumentList.Arguments.Count == 0 && n.Initializer is null,
        ObjectCreationExpressionSyntax n => (n.ArgumentList?.Arguments.Count ?? 0) == 0 && n.Initializer is null,
        MemberAccessExpressionSyntax m => m.ToString() is "string.Empty" or "String.Empty",
        InvocationExpressionSyntax i => i.ArgumentList.Arguments.Count == 0 && i.Expression.ToString().StartsWith("Array.Empty"),
        _ => false,
    };

    private string FirstLine(SyntaxNode node)
    {
        var text = Source[node.SpanStart..node.Span.End];
        var end = text.IndexOf('\n');
        return end < 0 ? text : text[..end];
    }

    // ── writing them in ──────────────────────────────────────────────────────

    public string Instrument(string hooks, IReadOnlyList<Edit> more)
    {
        var edits = new List<Edit>(more);
        foreach (var probe in Probes)
        {
            if (probe.Mode == ProbeMode.None) continue;
            var hit = $"global::{hooks}.Probe.H({probe.Id})";
            // `?? throw x` can't be wrapped whole: the probe goes around what is thrown.
            var span = probe.Node is ThrowExpressionSyntax thrown ? thrown.Expression.Span : probe.Node.Span;
            // At one place the outer probe opens first and closes last.
            var open = -span.Length;
            var close = int.MinValue / 2 + span.Length;
            if (probe.IsStatement)
            {
                var wrap = probe.Group is null;
                edits.Add(new Edit(span.Start, 0, wrap ? $"{{ {hit}; " : $"{hit}; ", open));
                if (wrap) edits.Add(new Edit(span.End, 0, " }", close));
            }
            else if (probe.Mode == ProbeMode.Value)
            {
                edits.Add(new Edit(span.Start, 0, $"({hit} ? (", open));
                edits.Add(new Edit(span.End, 0, ") : throw null!)", close));
            }
            else if (probe.Node.Parent is ArrowExpressionClauseSyntax arrow && arrow.Parent is { } member && member.GetLastToken().IsKind(SyntaxKind.SemicolonToken))
            {
                edits.Add(new Edit(arrow.ArrowToken.SpanStart, arrow.ArrowToken.Span.Length, $"{{ {hit};", open));
                edits.Add(new Edit(member.GetLastToken().SpanStart, 1, "; }", close));
            }
            else if (probe.Node.Parent is LambdaExpressionSyntax)
            {
                edits.Add(new Edit(span.Start, 0, $"{{ {hit}; ", open));
                edits.Add(new Edit(span.End, 0, "; }", close));
            }
            else probe.Mode = ProbeMode.None;
        }
        return Edits.Apply(Source, edits);
    }

    /// <summary>
    /// The compiler didn't take the probes on this line: try them the other way, then leave them out.
    /// False when there is nothing left to change.
    /// </summary>
    public bool Retreat(int line)
    {
        var candidates = Probes.Where(p => !p.IsStatement && p.Mode != ProbeMode.None).ToList();
        var here = candidates.Where(p => LineOf(p.Node.SpanStart) == line).ToList();
        if (here.Count == 0)
            here = candidates.Where(p => LineOf(p.Node.SpanStart) <= line && line <= LineOf(p.Node.Span.End)).ToList();
        foreach (var p in here)
            p.Mode = p.Mode == ProbeMode.Value && p.Node.Parent is LambdaExpressionSyntax or ArrowExpressionClauseSyntax ? ProbeMode.Block : ProbeMode.None;
        return here.Count > 0;
    }

    public bool GiveUpExpressions()
    {
        var left = Probes.Where(p => !p.IsStatement && p.Mode != ProbeMode.None).ToList();
        left.ForEach(p => p.Mode = ProbeMode.None);
        return left.Count > 0;
    }

    // ── web wiring ───────────────────────────────────────────────────────────

    [GeneratedRegex(@"\b(HttpContext|HttpRequest|HttpResponse|IResult|IActionResult|ActionResult|Results<|IEndpointRouteBuilder|RouteGroupBuilder|WebApplication|IApplicationBuilder|IServiceCollection)\b")]
    private static partial Regex WebType();

    [GeneratedRegex(@"^Map(Get|Post|Put|Delete|Patch|Methods|Fallback)?$")]
    private static partial Regex MapCall();

    /// <summary>
    /// The endpoint code a slice file may hold, which no scenario can run: methods that take or give
    /// HTTP things, and the handlers a Map… call names. The slice methods themselves stay.
    /// </summary>
    public List<SyntaxNode> Wiring(IReadOnlyList<SyntaxNode> slices)
    {
        var handlers = Root.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Where(c => c.Expression is MemberAccessExpressionSyntax m && MapCall().IsMatch(m.Name.Identifier.Text))
            .SelectMany(c => c.ArgumentList.Arguments.Select(a => a.Expression).OfType<IdentifierNameSyntax>())
            .Select(i => i.Identifier.Text)
            .ToHashSet();
        return Root.DescendantNodes()
            .Where(n => n switch
            {
                MethodDeclarationSyntax m => handlers.Contains(m.Identifier.Text)
                                             || WebType().IsMatch($"{m.ReturnType} {m.ParameterList}"),
                LocalFunctionStatementSyntax f => WebType().IsMatch($"{f.ReturnType} {f.ParameterList}"),
                _ => false,
            })
            .Where(n => !slices.Contains(n))
            .ToList();
    }

    // ── what nothing reached ─────────────────────────────────────────────────

    [GeneratedRegex(@"\b(Reject|Refus|Forbid|Deny|Denied)\w*\s*(<[^>()]*>)?\s*\(|\b(Invalid|NotFound|Conflict)\s*\(|\brejected\s*:", RegexOptions.IgnoreCase)]
    private static partial Regex Refusing();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    public static string Tidy(string code)
    {
        var s = Spaces().Replace(code, " ").Trim();
        return s.Length > 110 ? s[..110] : s;
    }

    /// <summary>The type's name as the export writes it (reflection's FullName).</summary>
    public static string FullName(TypeDeclarationSyntax type)
    {
        var name = type.Identifier.Text + (type.TypeParameterList is { } p ? $"`{p.Parameters.Count}" : "");
        for (var n = type.Parent; n is not null; n = n.Parent)
        {
            if (n is TypeDeclarationSyntax outer) name = $"{FullName(outer)}+{name}";
            if (n is TypeDeclarationSyntax) break;
            if (n is BaseNamespaceDeclarationSyntax space) name = $"{space.Name}.{name}";
        }
        return name;
    }

    /// <summary>The declarations of a slice method (all overloads).</summary>
    public List<MethodDeclarationSyntax> Methods(string type, string method) =>
        Root.DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Where(m => m.Identifier.Text == method && m.Parent is TypeDeclarationSyntax t && FullName(t) == type)
            .ToList();

    /// <summary>
    /// What the hits leave out, outermost first: neighbouring statements are one piece, and every
    /// refusal inside a piece is its own line. <paramref name="skip"/>: left out; <paramref name="only"/>: nothing outside these.
    /// </summary>
    public IEnumerable<Unreached> NotReached(string file, IReadOnlySet<int> hit, IReadOnlyList<SyntaxNode> skip, IReadOnlyList<SyntaxNode>? only = null)
    {
        var missed = Probes
            .Where(p => p.Mode != ProbeMode.None && !hit.Contains(p.Id) && !skip.Any(s => s.Span.Contains(p.Node.Span))
                        && (only is null || only.Any(s => s.Span.Contains(p.Node.Span))))
            .OrderBy(p => p.Node.SpanStart).ThenByDescending(p => p.Node.Span.Length)
            .ToList();

        var pieces = new List<List<Probe>>();
        foreach (var p in missed)
        {
            if (pieces.Any(piece => piece.Any(q => q.Node.Span.Contains(p.Node.Span)))) continue;
            var before = p.Group is null ? null : pieces.LastOrDefault(piece => piece[^1].Group == p.Group && piece[^1].Index == p.Index - 1);
            if (before is null) pieces.Add([p]);
            else before.Add(p);
        }

        var plain = WithoutComments();
        foreach (var piece in pieces)
        {
            var refusals = new List<Unreached>();
            if (piece[0].IsStatement)
            {
                var start = piece[0].Node.SpanStart;
                var lines = plain[start..piece[^1].Node.Span.End].Split('\n');
                for (var i = 0; i < lines.Length; i++)
                    if (Refusing().IsMatch(lines[i]))
                        refusals.Add(new Unreached(file, piece[0].Line + i, Tidy(lines[i]), "refusal"));
            }
            if (refusals.Count > 0)
            {
                foreach (var r in refusals) yield return r;
                continue;
            }
            if (piece.FirstOrDefault(p => !p.Noise) is not { } first) continue;
            var kind = Refusing().IsMatch(first.Code) ? "refusal" : first.Small ? "small" : "branch";
            yield return new Unreached(file, first.Line, Tidy(first.Code), kind);
        }
    }

    private string WithoutComments()
    {
        var text = Source.ToCharArray();
        foreach (var trivia in Root.DescendantTrivia(descendIntoTrivia: false))
            if (trivia.Kind() is SyntaxKind.SingleLineCommentTrivia or SyntaxKind.MultiLineCommentTrivia
                or SyntaxKind.SingleLineDocumentationCommentTrivia or SyntaxKind.MultiLineDocumentationCommentTrivia)
                for (var i = trivia.FullSpan.Start; i < trivia.FullSpan.End; i++)
                    if (text[i] != '\n') text[i] = ' ';
        return new string(text);
    }
}
