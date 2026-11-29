using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// A receiver that selects among several values, a coalesce or a switch, is each of them: a call, a setter or a field write
/// through it needs every value it selects to provide the tier, and a member that changes one of its own fields through a
/// selection needs borrowed of <c>this</c>, as it does through the field itself.
/// </summary>
[Trait("Tier", "2")]
public sealed class SelectionReceiverTests
{
    private readonly OwnedSlotFragments f = new();

    [Theory]
    [InlineData("coalesce", "frozen parameter", "MIST0231")]
    [InlineData("switch", "frozen parameter", "MIST0231")]
    [InlineData("coalesce", "readonly ref parameter", "MIST0231")]
    [InlineData("switch", "readonly ref parameter", "MIST0231")]
    [InlineData("coalesce", "frozen this", "MIST0231 MIST0232")]
    [InlineData("switch", "frozen this", "MIST0231 MIST0232")]
    [InlineData("coalesce", "owned local", "")]
    [InlineData("switch", "owned local", "")]
    public void ACallThroughASelectionNeedsTheTierOfEveryValueItSelects(string form, string root, string expected)
    {
        var (holder, onThis, declarations) = Root(root);
        var call = CallOn(Selection(form, holder), f.Rev, 37);

        var found = Judged(onThis, [.. declarations, Run(call)]);

        Assert.Equal(expected.Split(' ', StringSplitOptions.RemoveEmptyEntries), found.Select(diagnostic => diagnostic.Number.Value).Order());
        if(found.FirstOrDefault(diagnostic => diagnostic.Number.Value == "MIST0231") is { } mismatch)
        {
            Assert.Contains($"the receiver '{(root == "frozen this" ? "this" : "c")}.First'", mismatch.Message, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("setter", "frozen parameter", "MIST0231")]
    [InlineData("setter", "readonly ref parameter", "MIST0231")]
    [InlineData("setter", "frozen this", "MIST0231 MIST0232")]
    [InlineData("setter", "owned local", "")]
    [InlineData("field write", "frozen parameter", "MIST0570")]
    [InlineData("field write", "readonly ref parameter", "MIST0570")]
    [InlineData("field write", "frozen this", "MIST0232")]
    [InlineData("field write", "owned local", "")]
    public void AWriteThroughASelectionNeedsTheTierOfEveryValueItSelects(string write, string root, string expected)
    {
        var (holder, onThis, declarations) = Root(root);
        var selected = Selection("switch", holder);
        var target = write == "setter"
            ? new MemberAccessExpression(HandBuiltModel.Node(37), selected, "Q", f.Int32, member: new PropertyResult(Settable(), f.Engine, []))
            : Access(selected, f.Rpm, 37);

        var found = Judged(onThis, [.. declarations, Run(Assign(target, HandBuiltModel.Literal(f.Int32, 7L)))]);

        Assert.Equal(expected.Split(' ', StringSplitOptions.RemoveEmptyEntries), found.Select(diagnostic => diagnostic.Number.Value).Order());
    }

    [Theory]
    [InlineData("coalesce")]
    [InlineData("switch")]
    public void AGetterThatChangesItsReceiverThroughASelectionIsRefusedAtTheFieldItChanges(string form)
    {
        var getter = HandBuiltModel.Block(Run(CallOn(Selection(form, This(f.Rig)), f.Rev, 37)), new ReturnStatement(HandBuiltModel.Literal(f.Int32, 1L), f.Int32));
        var peek = new Property("Peek", f.Int32, DeclarationFragments.Public) { DeclaringType = f.Rig, Getter = new PropertyAccessor { Body = getter } };
        f.Rig.PropertiesList.Add(peek);

        using var entered = Entered();
        var found = f.Model.Analyze(new TierAnalyzer(), getter, owner: f.Rig, member: peek);

        Assert.Equal(["MIST0231", "MIST0571"], found.Select(diagnostic => diagnostic.Number.Value).Order());
        Assert.Contains("'this.First'", found.Single(diagnostic => diagnostic.Number.Value == "MIST0571").Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("a selection of this's fields", ThisTier.Borrowed)]
    [InlineData("a selection of an owned local's fields", ThisTier.None)]
    public void AMemberThatChangesASelectionOfItsFieldsNeedsBorrowed(string selected, ThisTier expected)
    {
        var other = Local("o", f.Rig, OwnershipKind.Owned);
        Statement[] body = selected == "a selection of this's fields"
            ? [Run(CallOn(Selection("switch", This(f.Rig)), f.Rev))]
            : [Declare(other, New(f.Rig)), Run(CallOn(Selection("switch", Ref(other)), f.Rev))];

        Assert.Equal(expected, new ThisTiers().Inferred(f.Body(f.Rig, "Use", null, body)));
    }

    private (Expression Holder, bool OnThis, Statement[] Declarations) Root(string root)
    {
        switch(root)
        {
            case "frozen parameter":
                return (Ref(Bound(Parameter("c", f.Rig, OwnershipKind.Frozen))), false, []);
            case "readonly ref parameter":
                var given = new Parameter("c", f.Rig, new ParameterModifier(IsReadonly: true, IsRef: true, OwnershipKind.Unrestricted));
                return (Ref(new LocalVariable("c", f.Rig) { Parameter = given, IsRef = true }), false, []);
            case "frozen this":
                return (This(f.Rig), true, []);
            default:
                var c = Local("c", f.Rig, OwnershipKind.Owned);
                return (Ref(c), false, [Declare(c, New(f.Rig))]);
        }
    }

    private List<Diagnostic> Judged(bool onThis, Statement[] statements)
    {
        var body = HandBuiltModel.Block(statements);
        var member = onThis ? new Method("Run", f.Void, [], DeclarationFragments.Public)
        {
            DeclaringType = f.Rig,
            DeclaredThisTier = ThisTier.Frozen,
            DeclarationNode = HandBuiltModel.Node(),
            Body = body,
        }
            : null;
        if(member is not null)
        {
            f.Rig.MethodsList.Add(member);
        }

        using var entered = Entered();
        return [.. new IProgramAnalyzer[] { new TierAnalyzer(), new LeaseWriteAnalyzer() }
            .SelectMany(analyzer => f.Model.Analyze(analyzer, body, owner: member is null ? null : f.Rig, member: member))];
    }

    private IDisposable Entered()
    {
        var unit = new CompilationUnit { SourcePath = "hand-built.mist" };
        unit.Types.Add(f.Rig);
        f.Model.Model.AddSelfAssembly("Probe", isLibrary: true).CompilationUnits.Add(unit);
        return FlowGraphs.Enter(f.Model.Model);
    }

    private Expression Selection(string form, Expression holder)
    {
        var first = Access(holder, f.First);
        var second = Access(holder, f.Second);
        if(form == "coalesce")
        {
            return new CoalesceExpression(HandBuiltModel.Node(), first, second, f.Engine);
        }

        var arms = new[] { new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), f.Int32, null), null, first), new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), f.Int32, null), null, second) };
        return new SwitchExpression(HandBuiltModel.Node(), HandBuiltModel.Literal(f.Int32, 1L), arms, f.Engine);
    }

    private Property Settable()
    {
        var property = new Property("Q", f.Int32, DeclarationFragments.Public)
        {
            DeclaringType = f.Engine,
            Getter = new PropertyAccessor { Body = HandBuiltModel.Block(new ReturnStatement(HandBuiltModel.Literal(f.Int32, 1L), f.Int32)) },
            Setter = new PropertyAccessor { Body = HandBuiltModel.Block() },
        };
        f.Engine.PropertiesList.Add(property);
        return property;
    }
}