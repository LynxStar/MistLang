using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// A local whose source another rule refuses is judged itself, at any depth of copies and narrowings -- an instantiation refused
/// where it is closed, a local whose own source is refused, a coalescing assignment used as a value, a .NET result in a
/// selection, a narrowing of <c>unknown</c> -- and a selection into an owned binding is judged leaf by leaf, so a lease beside a
/// fresh value is refused at that leaf and never becomes a second owner.
/// </summary>
[Trait("Tier", "2")]
public sealed class RefusedSourceSilenceTests
{
    private readonly OwnedSlotFragments f = new();

    [Theory]
    [InlineData("a call whose instantiation is refused", "MIST0569")]
    [InlineData("a local whose own source is refused", "MIST0569 MIST0569")]
    [InlineData("a pattern over a local whose own source is refused", "MIST0569 MIST0569")]
    [InlineData("a coalescing assignment used as a value", "MIST0229 MIST0229")]
    [InlineData("a pattern over a coalescing assignment used as a value", "MIST0229 MIST0229 MIST0569")]
    [InlineData("a coalescing whose fallback is a refused .NET result", "MIST0569 MIST0569")]
    [InlineData("a pattern over a refused narrowing of unknown", "MIST0569 MIST0569")]
    public void ALocalWhoseSourceIsRefusedElsewhereIsJudgedItself(string source, string expected)
    {
        if(source.Contains("coalescing assignment", StringComparison.Ordinal))
        {
            f.Engine.MethodsList.Add(new Method("Clone", f.Engine, [], DeclarationFragments.Public with { IsOwned = true }) { DeclaringType = f.Engine });
        }

        var optional = new UnionType([f.Engine, f.Void]);
        var e = Local("e", f.Engine, infers: true);
        var y = Local("y", f.Engine, infers: true);
        var h = Local("h", f.Engine, infers: true);
        var k = Bound(new Parameter("k", f.Engine, new ParameterModifier(false, false, OwnershipKind.Frozen)));
        var u = Local("u", optional, OwnershipKind.Owned);
        var w = Local("w", optional, infers: true);
        var anything = Bound(new Parameter("a", UnknownType.Instance));
        var call = source == "a call whose instantiation is refused" ? RefusedClosing(Ref(e)) : Unresolved();
        var coalescing = new AssignmentExpression(HandBuiltModel.Node(), Ref(u), new CloneExpression(HandBuiltModel.Node(), Ref(k)), optional, isCoalescing: true);
        Statement[] statements = source switch
        {
            "a call whose instantiation is refused" => [Declare(e, New(f.Engine)), Declare(y, call), Run(CallOn(Ref(y), f.Rev))],
            "a local whose own source is refused" => [Declare(e, call), Declare(y, Ref(e)), Run(CallOn(Ref(y), f.Rev))],
            "a coalescing assignment used as a value" => [Declare(u, null), Declare(w, Into(w, coalescing)), Run(Ref(w)), Test(Ref(u), e), Run(CallOn(Ref(e), f.Rev))],
            "a pattern over a coalescing assignment used as a value" => [Declare(u, null), Declare(w, Into(w, coalescing)), Test(Ref(w), h), Run(CallOn(Ref(h), f.Rev)),
                Test(Ref(u), e), Run(CallOn(Ref(e), f.Rev))],
            "a coalescing whose fallback is a refused .NET result" => [Declare(u, New(f.Engine)), Declare(w, new CoalesceExpression(HandBuiltModel.Node(), Ref(u), Foreign(), optional)),
                Test(Ref(w), h), Run(CallOn(Ref(h), f.Rev))],
            "a pattern over a refused narrowing of unknown" => [Declare(e, new AsExpression(HandBuiltModel.Node(), Ref(anything), f.Engine, AsConversionKind.Narrowing, null, f.Engine)),
                Test(Ref(e), h), Run(CallOn(Ref(h), f.Rev))],
            _ => [Declare(e, call), Test(Ref(e), h), Run(CallOn(Ref(h), f.Rev))],
        };
        var body = HandBuiltModel.Block(statements);
        using var entered = Entered();

        Assert.Equal(expected.Split(' ', StringSplitOptions.RemoveEmptyEntries), Diagnose(body).Select(diagnostic => diagnostic.Number.Value));
    }

    [Theory]
    [InlineData("a lease parameter", true)]
    [InlineData("a pattern lease", true)]
    [InlineData("a copy of a lease", true)]
    [InlineData("an owned local", false)]
    public void ASelectionIntoAnOwnedBindingIsJudgedAtEachLeaf(string leaf, bool refused)
    {
        var p = Bound(new Parameter("p", f.Ticket, new ParameterModifier(false, false, OwnershipKind.Frozen)));
        var o = Local("o", f.Ticket, infers: true);
        var held = Local("t", new UnionType([f.Ticket, f.Void]), OwnershipKind.Owned);
        var v = Local("v", f.Ticket, infers: true);
        var copy = Local("c", f.Ticket, infers: true);
        var x = Local("x", f.Ticket, infers: true);
        List<Statement> statements = [];
        Expression chosen = leaf switch
        {
            "a lease parameter" => Ref(p, 37),
            "a pattern lease" => Ref(v, 37),
            "a copy of a lease" => Ref(copy, 37),
            _ => Ref(o, 37),
        };
        if(leaf == "a pattern lease")
        {
            statements.Add(Declare(held, New(f.Ticket)));
            statements.Add(Run(new IsPatternExpression(HandBuiltModel.Node(), Ref(held), new TypeTestPattern(HandBuiltModel.Node(), f.Ticket, v), f.Int32)));
        }
        else if(leaf == "a copy of a lease")
        {
            statements.Add(Declare(copy, Ref(p)));
        }
        else if(leaf == "an owned local")
        {
            statements.Add(Declare(o, New(f.Ticket)));
        }

        statements.Add(Declare(x, Select(chosen, New(f.Ticket))));
        var body = HandBuiltModel.Block([.. statements]);
        using var entered = Entered();

        var found = f.Model.Analyze(new OwnershipAnalyzer(), body);
        Assert.Equal(refused ? ["MIST0264"] : [], found.Select(diagnostic => diagnostic.Number.Value));
        Assert.True(!refused || Assert.IsType<SourceRange>(found[0].Location).Offset == 37);
    }

    private InvocationExpression RefusedClosing(Expression argument)
    {
        var id = new Method("Id", f.Engine, [], new MemberModifiers { IsStatic = true });
        var t = new TypeParameter("T", 0, new ProgramModel.Model.Scopes.Scope(null), null) { DeclaringMethod = id };
        id.TypeParametersList.Add(t);
        id.ParametersList.Add(new Parameter("x", t));
        var call = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), id), [argument], f.Engine, id, [f.Engine]);
        f.Model.Model.ConstructorConstraintClosures.RecordMethod(id, [f.Engine], TypeSubstitution.Empty, call.Node);
        return call;
    }

    private static CloneExpression Into(LocalVariable local, Expression value)
    {
        return new CloneExpression(HandBuiltModel.Node(), value) { PendingInto = local };
    }

    private ExpressionStatement Test(Expression scrutinee, LocalVariable bound)
    {
        return Run(new IsPatternExpression(HandBuiltModel.Node(), scrutinee, new TypeTestPattern(HandBuiltModel.Node(), f.Engine, bound), f.Int32));
    }

    private InvocationExpression Foreign()
    {
        var make = new Method("Make", f.Engine, [], new MemberModifiers { IsStatic = true, IsClrProjected = true });
        return new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), make), [], f.Engine, make, []);
    }

    private InvocationExpression Unresolved()
    {
        return new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), f.Rev), [], f.Engine, null, []);
    }

    private SwitchExpression Select(Expression first, Expression second)
    {
        return new SwitchExpression(HandBuiltModel.Node(), HandBuiltModel.Literal(f.Int32, 0),
            [new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), f.Int32, null), null, first),
                new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), f.Int32, null), null, second)], first.Type);
    }

    private IReadOnlyList<Diagnostic> Diagnose(Block body)
    {
        return [.. f.Model.Analyze(new OwnershipAnalyzer(), body), .. f.Model.Analyze(new TierAnalyzer(), body), .. f.Model.Analyze(new TierInferenceAnalyzer(), body)];
    }

    private IDisposable Entered()
    {
        f.Model.Model.Clones = new CloneDerivation(f.Types);
        var unit = new CompilationUnit { SourcePath = "hand-built.mist" };
        unit.Types.AddRange(f.Types.OfType<DeclaredType>());
        f.Model.Model.AddSelfAssembly("Probe", isLibrary: true).CompilationUnits.Add(unit);
        return FlowGraphs.Enter(f.Model.Model);
    }
}