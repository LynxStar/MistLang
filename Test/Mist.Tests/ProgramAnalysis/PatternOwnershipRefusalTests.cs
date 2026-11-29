using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// ownership-v3 Requirements 10.3 and 10.4 over hand-built bodies: each refused pattern is one complaint among every
/// ownership rule that walks the body, and each admitted one is none.
/// </summary>
[Trait("Tier", "2")]
public sealed class PatternOwnershipRefusalTests
{
    private readonly OwnedSlotFragments f = new();

    [Theory]
    [InlineData("a var subpattern")]
    [InlineData("a typed subpattern")]
    [InlineData("a property pattern subpattern")]
    [InlineData("a switch arm")]
    [InlineData("a lambda")]
    public void ASubpatternBindingAnOwnedMemberIsRefusedOnce(string shape)
    {
        var x = Local("x", f.Dog, OwnershipKind.Owned);
        var c = Local("c", f.Engine);
        Pattern inner = shape switch
        {
            "a typed subpattern" => new TypeTestPattern(HandBuiltModel.Node(37), f.Engine, c),
            "a property pattern subpattern" => new PropertyPattern(HandBuiltModel.Node(37), f.Engine, [], c),
            _ => new CatchAllPattern(HandBuiltModel.Node(37), f.Engine, c),
        };
        var pattern = new PropertyPattern(HandBuiltModel.Node(), f.Dog, [Collar(inner)]);
        Expression tested = shape == "a switch arm"
            ? new SwitchExpression(HandBuiltModel.Node(), Ref(x), [new SwitchArm(HandBuiltModel.Node(), pattern, null, Number(1))], f.Int32)
            : Test(Ref(x), pattern);
        Statement use = shape == "a lambda"
            ? Run(new LambdaExpression(HandBuiltModel.Node(), [], null, HandBuiltModel.Block(Declare(x, New(f.Dog)), Run(tested)), false, f.Int32))
            : Run(tested);
        var body = shape == "a lambda" ? HandBuiltModel.Block(use) : HandBuiltModel.Block(Declare(x, New(f.Dog)), use);

        var refused = Assert.Single(Ownership(body));

        Assert.Equal("MIST0591", refused.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(refused.Location).Offset);
        Assert.StartsWith("This pattern binds 'c', an owned value inside the tested value 'x'", refused.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("a member of an owned value", "MIST0591")]
    [InlineData("a frozen lease itself", "MIST0231")]
    public void AUseOfAMemberBindingThePatternRefusesIsSilent(string bound, string number)
    {
        var member = bound == "a member of an owned value";
        var x = member ? Local("x", f.Dog, OwnershipKind.Owned) : Bound(Parameter("x", f.Dog, OwnershipKind.Frozen));
        var c = Local("c", member ? f.Engine : f.Dog);
        var use = member ? f.Rev : f.Method(f.Dog, "Wag", ThisTier.Borrowed);
        Pattern pattern = member
            ? new PropertyPattern(HandBuiltModel.Node(), f.Dog, [Collar(new CatchAllPattern(HandBuiltModel.Node(37), f.Engine, c))])
            : new TypeTestPattern(HandBuiltModel.Node(), f.Dog, c);
        Statement test = new IfStatement(Test(Ref(x), pattern), HandBuiltModel.Block(Run(CallOn(Ref(c), use, 37))), null);
        var body = member ? HandBuiltModel.Block(Declare(x, New(f.Dog)), test) : HandBuiltModel.Block(test);

        Assert.Equal(number, Assert.Single(Ownership(body)).Number.Value);
    }

    [Fact]
    public void AMovingNamedTupleIsRefusedOnceForItsOwnedElementAlone()
    {
        var pair = Tuple(f.Int32, f.Engine);
        var x = Local("x", pair, OwnershipKind.Owned);
        var elements = new List<Pattern> { new CatchAllPattern(HandBuiltModel.Node(), f.Int32, Local("a", f.Int32)), new CatchAllPattern(HandBuiltModel.Node(37), f.Engine, Local("e", f.Engine)) };
        var moving = new TuplePattern(HandBuiltModel.Node(), elements, pair, null, Local("t", pair)) { MovesScrutinee = true };
        var body = HandBuiltModel.Block(Declare(x, Literal(pair, Number(1), New(f.Engine))), Run(Test(Ref(x), moving)));

        var refused = Assert.Single(Ownership(body));

        Assert.Equal(("MIST0591", 37), (refused.Number.Value, Assert.IsType<SourceRange>(refused.Location).Offset));
    }

    [Theory]
    [InlineData("the payload", "MIST0591")]
    [InlineData("a member inside the payload", "MIST0591")]
    [InlineData("a move of a borrowed inspection", "MIST0592")]
    public void EverySiteOfAResultInspectionIsJudged(string shape, string? expected)
    {
        var results = new ResultModel();
        var inspection = results.Inspection(f.Rig, results.Text);
        var u = Bound(Parameter("u", inspection, OwnershipKind.Owned));
        var b = Bound(Parameter("b", inspection, OwnershipKind.Borrowed));
        Pattern payload = shape == "the payload"
            ? new TypeTestPattern(HandBuiltModel.Node(), f.Rig, Local("r", f.Rig))
            : new PropertyPattern(HandBuiltModel.Node(), f.Rig,
                [new PropertySubpattern(HandBuiltModel.Node(), "First", new CatchAllPattern(HandBuiltModel.Node(), f.Engine, Local("m", f.Engine)), f.Engine, new FieldResult(f.First, f.Rig, []))]);
        var tested = shape == "a move of a borrowed inspection"
            ? Test(Ref(b), new TypeTestPattern(HandBuiltModel.Node(), inspection, Local("t", inspection)) { MovesScrutinee = true })
            : Test(Ref(u), new TuplePattern(HandBuiltModel.Node(), [results.Tag(true), payload], inspection, null, null));

        Assert.Equal(expected, Ownership(HandBuiltModel.Block(Run(tested))).SingleOrDefault()?.Number.Value);
    }

    [Theory]
    [InlineData("a copyable member")]
    [InlineData("a var pattern")]
    [InlineData("a type test")]
    public void ABindingOfTheWholeValueOrACopyableMemberIsAdmitted(string shape)
    {
        var x = Local("x", f.Dog, OwnershipKind.Owned);
        Pattern pattern = shape switch
        {
            "a copyable member" => new PropertyPattern(HandBuiltModel.Node(), f.Dog,
                [new PropertySubpattern(HandBuiltModel.Node(), "Legs", new CatchAllPattern(HandBuiltModel.Node(), f.Int32, Local("v", f.Int32)), f.Int32, new FieldResult(f.Legs, f.Dog, []))]),
            "a var pattern" => new CatchAllPattern(HandBuiltModel.Node(), f.Dog, Local("y", f.Dog)),
            _ => new TypeTestPattern(HandBuiltModel.Node(), f.Dog, Local("d", f.Dog)),
        };

        Assert.Empty(Ownership(HandBuiltModel.Block(Declare(x, New(f.Dog)), Run(Test(Ref(x), pattern)))));
    }

    [Theory]
    [InlineData("a borrowed parameter", "the tested value 'b' is a borrowed parameter.")]
    [InlineData("a borrowed parameter in a switch arm", "the tested value 'b' is a borrowed parameter.")]
    [InlineData("this", "the tested value 'this' is the receiver.")]
    [InlineData("a selection", "the tested value is a selection, which names one of several values.")]
    [InlineData("a lending pattern variable", "the tested value 'e' is a pattern variable, which lends its value.")]
    public void AMovingPatternOverAValueTheBodyDoesNotOwnIsRefusedOnce(string source, string ending)
    {
        var b = Bound(Parameter("b", f.Engine, OwnershipKind.Borrowed));
        var first = Local("first", f.Engine, OwnershipKind.Owned);
        var second = Local("second", f.Engine, OwnershipKind.Owned);
        var lent = Local("e", f.Engine);
        var (scrutinee, type) = source switch
        {
            "a borrowed parameter" or "a borrowed parameter in a switch arm" => ((Expression)Ref(b), (ProgramModel.Contracts.Types.IMistType)f.Engine),
            "this" => (This(f.Rig), f.Rig),
            "a lending pattern variable" => (Ref(lent), f.Engine),
            _ => (new CoalesceExpression(HandBuiltModel.Node(), Ref(first), Ref(second), f.Engine), f.Engine),
        };
        var moving = new TypeTestPattern(HandBuiltModel.Node(37), type, Local("t", type)) { MovesScrutinee = true };
        Expression tested = source switch
        {
            "a borrowed parameter in a switch arm" => Arm(scrutinee, moving),
            "a lending pattern variable" => And(Test(Ref(first), new TypeTestPattern(HandBuiltModel.Node(), f.Engine, lent)), Test(scrutinee, moving)),
            _ => Test(scrutinee, moving),
        };
        var member = f.Body(f.Rig, "M", ThisTier.Owned, Declare(first, New(f.Engine)), Declare(second, New(f.Engine)), Run(tested));

        var refused = Assert.Single(Ownership(member.Body!, member));

        Assert.Equal(("MIST0592", 37), (refused.Number.Value, Assert.IsType<SourceRange>(refused.Location).Offset));
        Assert.EndsWith(ending, refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AMovingPatternOverAFieldInItsTypesOwnDropIsAdmitted()
    {
        var moving = new TypeTestPattern(HandBuiltModel.Node(37), f.Engine, Local("t", f.Engine)) { MovesScrutinee = true };
        var member = f.Body(f.Rig, "Drop", ThisTier.Owned, Run(Test(Access(This(f.Rig), f.First), moving)));

        Assert.Empty(Ownership(member.Body!, member));
    }

    [Theory]
    [InlineData("a field of this", "this.First")]
    [InlineData("a field of this in a switch arm", "this.First")]
    [InlineData("a field of a borrowed parameter", "p.First")]
    public void AMovingPatternOverAFieldIsAMoveOutOfItAndAMoveFromNoOwner(string source, string location)
    {
        var p = Bound(Parameter("p", f.Rig, OwnershipKind.Borrowed));
        var field = source == "a field of a borrowed parameter" ? Access(Ref(p), f.First, 37) : Access(This(f.Rig), f.First, 37);
        var moving = new TypeTestPattern(HandBuiltModel.Node(), f.Engine, Local("e", f.Engine)) { MovesScrutinee = true };
        var member = f.Body(f.Rig, "M", ThisTier.Borrowed, Run(source.EndsWith("a switch arm", StringComparison.Ordinal) ? Arm(field, moving) : Test(field, moving)));

        var found = Ownership(member.Body!, member);

        Assert.Equal(["MIST0584", "MIST0592"], found.Select(diagnostic => diagnostic.Number.Value));
        var refused = found[0];
        Assert.Equal(37, Assert.IsType<SourceRange>(refused.Location).Offset);
        Assert.StartsWith($"Cannot move into a pattern '{location}'", refused.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("an owned local")]
    [InlineData("an owned parameter")]
    [InlineData("a temporary")]
    [InlineData("an owned local in a switch arm")]
    [InlineData("an inferred candidate")]
    [InlineData("a binding an earlier moving pattern made")]
    public void AMovingPatternOverWhatTheBodyOwnsIsAdmitted(string source)
    {
        var x = Local("x", f.Engine, OwnershipKind.Owned);
        var candidate = Local("c", f.Engine, infers: true);
        var owned = Bound(Parameter("o", f.Engine, OwnershipKind.Owned));
        var e = Local("e", f.Engine);
        var moving = new TypeTestPattern(HandBuiltModel.Node(), f.Engine, e) { MovesScrutinee = true };
        Statement[] statements = source switch
        {
            "an owned local" => [Declare(x, New(f.Engine)), Run(Test(Ref(x), moving))],
            "an owned parameter" => [Run(Test(Ref(owned), moving))],
            "an owned local in a switch arm" => [Declare(x, New(f.Engine)), Run(Arm(Ref(x), moving))],
            "an inferred candidate" => [Declare(candidate, New(f.Engine)), Run(Test(Ref(candidate), moving))],
            "a binding an earlier moving pattern made" => [Declare(x, New(f.Engine)),
                Run(And(Test(Ref(x), moving), Test(Ref(e), new TypeTestPattern(HandBuiltModel.Node(), f.Engine, Local("t", f.Engine)) { MovesScrutinee = true })))],
            _ => [Run(Test(New(f.Engine), moving))],
        };
        var member = f.Body(f.Rig, "M", null, statements);

        Assert.Empty(Ownership(member.Body!, member));
    }

    [Fact]
    public void AMovingPatternOverALeaseValuedLocalIsAFailedInferenceAndALeaseViolation()
    {
        var b = Bound(Parameter("b", f.Ticket, OwnershipKind.Borrowed));
        var x = Local("x", f.Ticket, infers: true);
        var moving = new TypeTestPattern(HandBuiltModel.Node(), f.Ticket, Local("t", f.Ticket)) { MovesScrutinee = true };
        var body = HandBuiltModel.Block(Declare(x, Ref(b)), Run(Test(Ref(x, 37), moving)));

        var refused = Ownership(body);

        Assert.Equal([("MIST0229", 37), ("MIST0264", 0), ("MIST0569", 37)], refused.Select(diagnostic => (diagnostic.Number.Value, Assert.IsType<SourceRange>(diagnostic.Location).Offset)));
    }

    [Fact]
    public void AMovingPatternOverAnAssignmentToALeaseValuedLocalIsAFailedInferenceAndALeaseViolation()
    {
        var b = Bound(Parameter("b", f.Ticket, OwnershipKind.Borrowed));
        var c = Bound(Parameter("c", f.Ticket, OwnershipKind.Borrowed));
        var y = Local("y", f.Ticket, infers: true);
        var moving = new TypeTestPattern(HandBuiltModel.Node(), f.Ticket, Local("t", f.Ticket)) { MovesScrutinee = true };
        var body = HandBuiltModel.Block(Declare(y, Ref(b)), Run(Test(Assign(Ref(y, 37), Ref(c)), moving)));

        Assert.Equal(["MIST0229", "MIST0264", "MIST0264", "MIST0569"], Ownership(body).Select(diagnostic => diagnostic.Number.Value));
    }

    [Theory]
    [InlineData("a plain test", ThisTier.None)]
    [InlineData("a moving test", ThisTier.Owned)]
    [InlineData("a moving test of an assignment to it", ThisTier.Owned)]
    [InlineData("a moving switch arm", ThisTier.Owned)]
    public void AMovingPatternAsksItsScrutineeLocalForOwnership(string shape, ThisTier expected)
    {
        var x = Local("x", f.Engine, infers: true);
        var pattern = new TypeTestPattern(HandBuiltModel.Node(), f.Engine, Local("e", f.Engine)) { MovesScrutinee = shape != "a plain test" };
        Expression tested = shape switch
        {
            "a moving test of an assignment to it" => Test(Assign(Ref(x), New(f.Engine)), pattern),
            "a moving switch arm" => Arm(Ref(x), pattern),
            _ => Test(Ref(x), pattern),
        };
        var body = HandBuiltModel.Block(Declare(x, New(f.Engine)), Run(tested));

        Assert.Equal(expected, LocalDemands.Of(body, new ThisTiers()).Required(x));
    }

    [Theory]
    [InlineData("a slot borrow in the condition")]
    [InlineData("a write in the condition")]
    [InlineData("an exchange in the condition")]
    [InlineData("a slot borrow after a test no branch guards")]
    [InlineData("a slot borrow in the branch")]
    [InlineData("a move in the condition")]
    [InlineData("a slot borrow in a guard before a catch-all")]
    [InlineData("a borrow of a struct binding in the condition")]
    public void AnOwningBindingChangedBeforeItsRegionIsEnteredTakesItsValueThere(string change)
    {
        f.Ticket.MethodsList.Add(new Method("Drop", f.Void, [], default) { DeclaringType = f.Ticket });
        var plate = new StructType("Plate", "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>())
        {
            Modifiers = DeclarationFragments.Public with { Discipline = SubstructuralDiscipline.Linear },
        };
        plate.MethodsList.Add(new Method("Drop", f.Void, [], default) { DeclaringType = plate });
        var structure = change == "a borrow of a struct binding in the condition";
        var type = structure ? (ProgramModel.Contracts.Types.IMistType)plate : f.Ticket;
        var renew = Static("Renew", f.Model.Type("Boolean"), new Parameter("t", f.Ticket, new ParameterModifier(IsReadonly: false, IsRef: true, OwnershipKind.Borrowed)) { DeclarationNode = DeclarationFragments.At<ParameterNode>(0) });
        var burn = Static("Burn", f.Model.Type("Boolean"), new Parameter("t", f.Ticket, new ParameterModifier(IsReadonly: false, IsRef: false, OwnershipKind.Owned)) { DeclarationNode = DeclarationFragments.At<ParameterNode>(0) });
        var bump = Static("Bump", f.Model.Type("Boolean"), new Parameter("p", plate, new ParameterModifier(IsReadonly: false, IsRef: false, OwnershipKind.Borrowed)) { DeclarationNode = DeclarationFragments.At<ParameterNode>(0) });
        var x = Local("x", type, OwnershipKind.Owned);
        var t = Local("t", type, OwnershipKind.Owned);
        var moving = new TypeTestPattern(HandBuiltModel.Node(), type, t) { MovesScrutinee = true };
        var test = Test(Ref(x), moving);
        Expression changed = change switch
        {
            "a write in the condition" => Test(new AssignmentExpression(HandBuiltModel.Node(), Ref(t), New(f.Ticket), f.Ticket), new TypeTestPattern(HandBuiltModel.Node(), f.Ticket, null)),
            "an exchange in the condition" => Call(burn, new ReplaceExpression(HandBuiltModel.Node(), Ref(t), New(f.Ticket), f.Ticket)),
            "a move in the condition" => Call(burn, Ref(t)),
            "a borrow of a struct binding in the condition" => Call(bump, Ref(t)),
            _ => Call(renew, Ref(t)),
        };
        Statement statement = change switch
        {
            "a slot borrow in the branch" => new IfStatement(test, HandBuiltModel.Block(Run(changed)), null),
            "a slot borrow after a test no branch guards" => Run(And(test, changed)),
            "a slot borrow in a guard before a catch-all" => Run(new SwitchExpression(HandBuiltModel.Node(), Ref(x),
                [new SwitchArm(HandBuiltModel.Node(), moving, changed, Number(1)), new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), type, null), null, Number(0))], f.Int32)),
            _ => new IfStatement(And(test, changed), HandBuiltModel.Block(), null),
        };

        Assert.Empty(Ownership(HandBuiltModel.Block(Declare(x, New(type)), statement)));
    }

    [Theory]
    [InlineData("a refused move out of a field, then a drop of its holder", "MIST0584 MIST0592")]
    [InlineData("a move out of a context binding handed on in the branch", "MIST0592")]
    [InlineData("a move out of a lease-valued local handed on in the branch", "MIST0229 MIST0229 MIST0264 MIST0569")]
    public void ARefusedMovingPatternIsJudgedByEachRuleItBreaks(string shape, string expected)
    {
        f.Ticket.MethodsList.Add(new Method("Drop", f.Void, [], default) { DeclaringType = f.Ticket });
        var drop = new Method("Drop", f.Void, [], default) { DeclaringType = f.Rig };
        f.Rig.MethodsList.Add(drop);
        var burn = Static("Burn", f.Void, new Parameter("t", f.Ticket, new ParameterModifier(IsReadonly: false, IsRef: false, OwnershipKind.Owned)) { DeclarationNode = DeclarationFragments.At<ParameterNode>(0) });
        var spend = Static("Spend", f.Void, new Parameter("e", f.Engine, new ParameterModifier(IsReadonly: false, IsRef: false, OwnershipKind.Owned)) { DeclarationNode = DeclarationFragments.At<ParameterNode>(0) });
        var p = Bound(Parameter("p", f.Rig, OwnershipKind.Owned));
        var b = Bound(Parameter("b", f.Ticket, OwnershipKind.Borrowed));
        var w = new LocalVariable("w", f.Ticket) { IsContextBound = true };
        var x = Local("x", f.Ticket, infers: true);
        var t = Local("t", f.Ticket, OwnershipKind.Owned);
        var e = Local("e", f.Engine, OwnershipKind.Owned);
        Statement[] statements = shape switch
        {
            "a refused move out of a field, then a drop of its holder" =>
            [
                new IfStatement(Test(Access(Ref(p), f.First), new TypeTestPattern(HandBuiltModel.Node(), f.Engine, e) { MovesScrutinee = true }), HandBuiltModel.Block(Run(Call(spend, Ref(e)))), null),
                Run(CallOn(Ref(p), drop)),
            ],
            "a move out of a context binding handed on in the branch" =>
            [
                new WithBlockStatement(New(f.Ticket), HandBuiltModel.Block(
                    new IfStatement(Test(Ref(w), new TypeTestPattern(HandBuiltModel.Node(), f.Ticket, t) { MovesScrutinee = true }), HandBuiltModel.Block(Run(Call(burn, Ref(t)))), null)), w),
            ],
            _ =>
            [
                Declare(x, Ref(b)),
                new IfStatement(Test(Ref(x), new TypeTestPattern(HandBuiltModel.Node(), f.Ticket, t) { MovesScrutinee = true }), HandBuiltModel.Block(Run(Call(burn, Ref(t)))), null),
            ],
        };

        Assert.Equal(expected, string.Join(' ', Ownership(HandBuiltModel.Block(statements)).Select(diagnostic => diagnostic.Number.Value).Order()));
    }

    [Theory]
    [InlineData("a lease of a field", "MIST0234")]
    [InlineData("a lease of a field under a lease", "MIST0229 MIST0229")]
    public void AHolderHandedOnUnderANestedPatternLeaseIsRefusedAtTheMove(string shape, string expected)
    {
        var spend = Static("Spend", f.Void, new Parameter("r", f.Rig, new ParameterModifier(IsReadonly: false, IsRef: false, OwnershipKind.Owned)) { DeclarationNode = DeclarationFragments.At<ParameterNode>(0) });
        var x = Local("x", f.Rig, OwnershipKind.Owned);
        var a = Local("a", f.Rig, infers: true);
        var e = Local("e", f.Engine, infers: true);
        var lent = shape == "a lease of a field" ? Ref(x) : Ref(a);
        var inner = new IfStatement(Test(Access(lent, f.First), new TypeTestPattern(HandBuiltModel.Node(), f.Engine, e)),
            HandBuiltModel.Block(Run(Call(spend, Ref(x, 37))), Run(CallOn(Ref(e), f.Rev))), null);
        Statement statement = shape == "a lease of a field" ? inner : new IfStatement(Test(Ref(x), new TypeTestPattern(HandBuiltModel.Node(), f.Rig, a)), HandBuiltModel.Block(inner), null);

        var refused = Ownership(HandBuiltModel.Block(Declare(x, New(f.Rig)), statement));

        Assert.Equal(expected.Split(' '), refused.Select(diagnostic => diagnostic.Number.Value));
        Assert.All(refused, diagnostic => Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset));
    }

    private PropertySubpattern Collar(Pattern pattern)
    {
        return new PropertySubpattern(HandBuiltModel.Node(), "Collar", pattern, f.Engine, new FieldResult(f.Collar, f.Dog, []));
    }

    private IsPatternExpression Test(Expression scrutinee, Pattern pattern)
    {
        return new IsPatternExpression(HandBuiltModel.Node(), scrutinee, pattern, f.Model.Type("Boolean"));
    }

    private SwitchExpression Arm(Expression scrutinee, Pattern pattern)
    {
        return new SwitchExpression(HandBuiltModel.Node(), scrutinee, [new SwitchArm(HandBuiltModel.Node(), pattern, null, Number(1))], f.Int32);
    }

    private BinaryExpression And(Expression left, Expression right)
    {
        return new BinaryExpression(HandBuiltModel.Node(), left, BinaryOperatorKind.LogicalAnd, right, f.Model.Type("Boolean"));
    }

    private LiteralExpression Number(long value)
    {
        return HandBuiltModel.Literal(f.Int32, value);
    }

    private IReadOnlyList<Diagnostic> Ownership(Block body, Method? member = null)
    {
        IProgramAnalyzer[] analyzers =
        [
            new OwnershipAnalyzer(), new SlotMoveAnalyzer(), new HandOutAnalyzer(), new PatternOwnershipAnalyzer(), new TierInferenceAnalyzer(),
            new TierAnalyzer(), new ExchangeAnalyzer(), new DeclarationTierAnalyzer(),
        ];
        return [.. analyzers.SelectMany(analyzer => f.Model.Analyze(analyzer, body, f.Types, member is null ? null : f.Rig, member))];
    }
}