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
/// selection needs borrowed of <c>this</c>, as it does through the field itself. A selection of structs is a copy, so only
/// what is reached through a reference read out of it is a selected value's.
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

    [Theory]
    [InlineData("coalesce", "frozen parameter", "MIST0570")]
    [InlineData("switch", "frozen parameter", "MIST0570")]
    [InlineData("coalesce", "readonly ref parameter", "MIST0570")]
    [InlineData("switch", "readonly ref parameter", "MIST0570")]
    [InlineData("coalesce", "frozen this", "MIST0232")]
    [InlineData("switch", "frozen this", "MIST0232")]
    [InlineData("coalesce", "owned local", "")]
    [InlineData("switch", "owned local", "")]
    public void AWriteBelowAReferenceReadOutOfASelectionOfStructsNeedsTheTierOfEveryValueItSelects(string form, string root, string expected)
    {
        var (holder, onThis, declarations) = Root(root);
        var target = Access(Access(Gauges(form, holder), Edge), f.Rpm, 37);

        var found = Judged(onThis, [.. declarations, Run(Assign(target, HandBuiltModel.Literal(f.Int32, 7L)))]);

        Assert.Equal(expected.Split(' ', StringSplitOptions.RemoveEmptyEntries), found.Select(diagnostic => diagnostic.Number.Value).Order());
    }

    [Theory]
    [InlineData("frozen parameter")]
    [InlineData("readonly ref parameter")]
    [InlineData("frozen this")]
    public void AWriteIntoTheCopyASelectionOfStructsYieldsChangesNoValueItSelects(string root)
    {
        var (holder, onThis, declarations) = Root(root);
        var target = Access(Gauges("switch", holder), Edge, 37);

        var found = Judged(onThis, [.. declarations, Run(Assign(target, New(f.Engine)))]);

        Assert.Empty(found);
    }

    [Theory]
    [InlineData("a call below a selection of this's struct fields", ThisTier.Borrowed)]
    [InlineData("a write below a selection of this's struct fields", ThisTier.Borrowed)]
    [InlineData("a borrowed lend below a selection of this's struct fields", ThisTier.Borrowed)]
    [InlineData("a call below a selection of an owned local's struct fields", ThisTier.None)]
    public void AMemberThatChangesAReferenceReadOutOfASelectionOfItsStructFieldsNeedsBorrowed(string change, ThisTier expected)
    {
        var other = Local("o", f.Rig, OwnershipKind.Owned);
        var bump = Static("Bump", f.Void, Parameter("e", f.Engine, OwnershipKind.Borrowed));
        var edge = Access(Gauges("switch", change.EndsWith("owned local's struct fields", StringComparison.Ordinal) ? Ref(other) : This(f.Rig)), Edge);
        Statement[] body = change switch
        {
            "a write below a selection of this's struct fields" => [Run(Assign(Access(edge, f.Rpm), HandBuiltModel.Literal(f.Int32, 7L)))],
            "a borrowed lend below a selection of this's struct fields"
                => [Run(new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), bump), [edge], f.Void, bump, [f.Engine]))],
            "a call below a selection of an owned local's struct fields" => [Declare(other, New(f.Rig)), Run(CallOn(edge, f.Rev))],
            _ => [Run(CallOn(edge, f.Rev))],
        };

        Assert.Equal(expected, new ThisTiers().Inferred(f.Body(f.Rig, "Use", null, body)));
    }

    [Fact]
    public void AGetterThatWritesBelowASelectionOfItsStructFieldsIsRefusedAtTheChange()
    {
        var getter = HandBuiltModel.Block(
            Run(Assign(Access(Access(Gauges("switch", This(f.Rig)), Edge), f.Rpm, 37), HandBuiltModel.Literal(f.Int32, 7L))),
            new ReturnStatement(HandBuiltModel.Literal(f.Int32, 1L), f.Int32));
        var peek = new Property("Peek", f.Int32, DeclarationFragments.Public) { DeclaringType = f.Rig, Getter = new PropertyAccessor { Body = getter } };
        f.Rig.PropertiesList.Add(peek);

        using var entered = Entered();
        var found = f.Model.Analyze(new TierAnalyzer(), getter, owner: f.Rig, member: peek);

        Assert.Equal(["MIST0571"], found.Select(diagnostic => diagnostic.Number.Value));
    }

    [Theory]
    [InlineData("cast", "frozen parameter", "MIST0231")]
    [InlineData("as", "frozen parameter", "MIST0231")]
    [InlineData("cast", "readonly ref parameter", "MIST0231")]
    [InlineData("as", "readonly ref parameter", "MIST0231")]
    [InlineData("cast", "frozen this", "MIST0231 MIST0232")]
    [InlineData("as", "frozen this", "MIST0231 MIST0232")]
    [InlineData("cast", "owned local", "")]
    [InlineData("as", "owned local", "")]
    [InlineData("bang", "frozen parameter", "MIST0231")]
    [InlineData("bang", "readonly ref parameter", "MIST0231")]
    [InlineData("bang", "frozen this", "MIST0231 MIST0232")]
    [InlineData("bang", "owned local", "")]
    public void ACallThroughAWrapperNeedsTheTierOfThePlaceItDenotes(string form, string root, string expected)
    {
        var (holder, onThis, declarations) = Root(root);
        var call = CallOn(Wrapped(form, Access(holder, f.First)), f.Rev, 37);

        var found = Judged(onThis, [.. declarations, Run(call)]);

        Assert.Equal(expected.Split(' ', StringSplitOptions.RemoveEmptyEntries), found.Select(diagnostic => diagnostic.Number.Value).Order());
        if(found.FirstOrDefault(diagnostic => diagnostic.Number.Value == "MIST0231") is { } mismatch)
        {
            Assert.Contains($"the receiver '{(root == "frozen this" ? "this" : "c")}.First'", mismatch.Message, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("frozen parameter", "MIST0231")]
    [InlineData("owned local", "")]
    public void ASetterThroughAWrapperNeedsTheTierOfThePlaceItDenotes(string root, string expected)
    {
        var (holder, onThis, declarations) = Root(root);
        var target = new MemberAccessExpression(HandBuiltModel.Node(37), Wrapped("cast", Access(holder, f.First)), "Q", f.Int32, member: new PropertyResult(Settable(), f.Engine, []));

        var found = Judged(onThis, [.. declarations, Run(Assign(target, HandBuiltModel.Literal(f.Int32, 7L)))]);

        Assert.Equal(expected.Split(' ', StringSplitOptions.RemoveEmptyEntries), found.Select(diagnostic => diagnostic.Number.Value));
    }

    [Theory]
    [InlineData("indexer setter", "frozen parameter", "MIST0231")]
    [InlineData("indexer setter", "owned local", "")]
    [InlineData("compound on a property", "frozen parameter", "MIST0231")]
    [InlineData("compound on a property", "owned local", "")]
    public void AnIndexerSetterOrACompoundThroughAWrapperNeedsTheTierOfThePlaceItDenotes(string write, string root, string expected)
    {
        var (holder, onThis, declarations) = Root(root);
        var wrapped = Wrapped("cast", Access(holder, f.First));
        Expression change = write == "indexer setter"
            ? Assign(new IndexExpression(HandBuiltModel.Node(37), wrapped, HandBuiltModel.Literal(f.Int32, 0L), f.Int32) { Indexer = SettableIndexer() }, HandBuiltModel.Literal(f.Int32, 7L))
            : new CompoundAssignmentExpression(
                HandBuiltModel.Node(37), new MemberAccessExpression(HandBuiltModel.Node(37), wrapped, "Q", f.Int32, member: new PropertyResult(Settable(), f.Engine, [])),
                BinaryOperatorKind.Add, HandBuiltModel.Literal(f.Int32, 1L), f.Int32, null, IncrementForm.None);

        var found = Judged(onThis, [.. declarations, Run(change)]);

        Assert.Equal(expected.Split(' ', StringSplitOptions.RemoveEmptyEntries), found.Select(diagnostic => diagnostic.Number.Value));
    }

    [Theory]
    [InlineData("readonly ref parameter", "MIST0231")]
    [InlineData("frozen parameter", "")]
    public void AFrozenCallThroughAWrapperNeedsFrozenOfThePlaceItDenotes(string root, string expected)
    {
        var look = f.Method(f.Engine, "Look", ThisTier.Frozen);
        var (holder, onThis, declarations) = Root(root);

        var found = Judged(onThis, [.. declarations, Run(CallOn(Wrapped("cast", Access(holder, f.First)), look, 37))]);

        Assert.Equal(expected.Split(' ', StringSplitOptions.RemoveEmptyEntries), found.Select(diagnostic => diagnostic.Number.Value));
    }

    [Theory]
    [InlineData("a cast of this's field", ThisTier.Borrowed)]
    [InlineData("an as of this's field", ThisTier.Borrowed)]
    [InlineData("a field of a cast of this", ThisTier.Borrowed)]
    [InlineData("a bang of this's field", ThisTier.Borrowed)]
    [InlineData("a cast of an owned local's field", ThisTier.None)]
    public void AMemberThatChangesThroughAWrapperOfThisNeedsBorrowed(string change, ThisTier expected)
    {
        var other = Local("o", f.Rig, OwnershipKind.Owned);
        var receiver = change switch
        {
            "an as of this's field" => Wrapped("as", Access(This(f.Rig), f.First)),
            "a bang of this's field" => Wrapped("bang", Access(This(f.Rig), f.First)),
            "a field of a cast of this" => Access(new CastExpression(HandBuiltModel.Node(), This(f.Rig), f.Rig, [], f.Rig), f.First),
            "a cast of an owned local's field" => Wrapped("cast", Access(Ref(other), f.First)),
            _ => Wrapped("cast", Access(This(f.Rig), f.First)),
        };
        Statement[] body = change == "a cast of an owned local's field" ? [Declare(other, New(f.Rig)), Run(CallOn(receiver, f.Rev))] : [Run(CallOn(receiver, f.Rev))];

        Assert.Equal(expected, new ThisTiers().Inferred(f.Body(f.Rig, "Use", null, body)));
    }

    [Fact]
    public void ACallThroughACastOfAStructIsOnTheCopyAndNotReadThroughToItsPlace()
    {
        var peek = f.Method(f.Margin, "Peek", ThisTier.Frozen);
        var (holder, onThis, declarations) = Root("readonly ref parameter");
        var left = Access(holder, f.Rig.FieldsList.Find(field => field.Name == "Left") ?? Hold(f.Rig, "Left", f.Margin));

        var found = Judged(onThis, [.. declarations, Run(CallOn(new CastExpression(HandBuiltModel.Node(), left, f.Margin, [], f.Margin), peek, 37))]);

        Assert.Empty(found);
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

    private static Expression Wrapped(string form, Expression place)
    {
        return form switch
        {
            "cast" => new CastExpression(HandBuiltModel.Node(), place, place.Type, [], place.Type),
            "bang" => new ResultIdentityExpression(HandBuiltModel.Node(), place),
            _ => new AsExpression(HandBuiltModel.Node(), place, place.Type, AsConversionKind.Identity, null, place.Type),
        };
    }

    private Indexer SettableIndexer()
    {
        var indexer = new Indexer(f.Int32, [new Parameter("at", f.Int32)], DeclarationFragments.Public)
        {
            DeclaringType = f.Engine,
            Getter = new PropertyAccessor { Body = HandBuiltModel.Block(new ReturnStatement(HandBuiltModel.Literal(f.Int32, 1L), f.Int32)) },
            Setter = new PropertyAccessor { Body = HandBuiltModel.Block() },
        };
        f.Engine.IndexersList.Add(indexer);
        return indexer;
    }

    private Field Edge => f.Margin.FieldsList.Single();

    private Expression Gauges(string form, Expression holder)
    {
        var first = Access(holder, f.Rig.FieldsList.Find(field => field.Name == "Left") ?? Hold(f.Rig, "Left", f.Margin));
        var second = Access(holder, f.Rig.FieldsList.Find(field => field.Name == "Right") ?? Hold(f.Rig, "Right", f.Margin));
        if(form == "coalesce")
        {
            return new CoalesceExpression(HandBuiltModel.Node(), first, second, f.Margin);
        }

        var arms = new[] { new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), f.Int32, null), null, first), new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), f.Int32, null), null, second) };
        return new SwitchExpression(HandBuiltModel.Node(), HandBuiltModel.Literal(f.Int32, 1L), arms, f.Margin);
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