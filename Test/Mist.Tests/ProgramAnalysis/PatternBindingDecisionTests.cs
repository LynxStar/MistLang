using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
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

[Trait("Tier", "1")]
public sealed class PatternBindingDecisionTests
{
    private readonly OwnedSlotFragments f = new();

    [Fact]
    public void OnlyTheElementAResultInspectionHandsOutIsItsPayload()
    {
        var results = new ResultModel();
        var inspection = results.Inspection(f.Rig, results.Text);
        var u = Local("u", inspection, OwnershipKind.Owned);
        var whole = Local("whole", inspection);
        var payload = Local("payload", f.Rig);
        var member = Local("member", f.Engine);
        var inner = new PropertyPattern(HandBuiltModel.Node(), f.Rig,
            [new PropertySubpattern(HandBuiltModel.Node(), "First", new CatchAllPattern(HandBuiltModel.Node(), f.Engine, member), f.Engine, new FieldResult(f.First, f.Rig, []))], payload);
        var tuple = new TuplePattern(HandBuiltModel.Node(), [results.Tag(true), inner], inspection, null, null);
        var both = new ConjunctionPattern(HandBuiltModel.Node(), inspection, [new CatchAllPattern(HandBuiltModel.Node(), inspection, whole), tuple]);

        var sites = PatternBindings.Sites([Test(Ref(u), both)]).ToDictionary(site => site.Binding.Name, site => site.Payload);

        Assert.Equal(new Dictionary<string, bool> { ["whole"] = false, ["payload"] = true, ["member"] = false }, sites);
    }

    [Fact]
    public void ATopLevelTypeTestBindsTheWholeValueOfItsTest()
    {
        var x = Local("x", f.Engine, OwnershipKind.Owned);
        var e = Local("e", f.Engine);
        var test = Test(Ref(x), new TypeTestPattern(HandBuiltModel.Node(), f.Engine, e));

        var site = Assert.Single(PatternBindings.Sites([test]));

        Assert.Equal((e, test, false, false, true), (site.Binding, site.Test, site.Nested, site.Moves, site.ThroughFields));
        Assert.Same(test.Scrutinee, site.Scrutinee);
    }

    [Theory]
    [InlineData("type test")]
    [InlineData("named tuple")]
    public void AnOwnedPatternMovesItsScrutinee(string shape)
    {
        var x = Local("x", f.Engine, OwnershipKind.Owned);
        var t = Local("t", f.Engine);
        Pattern pattern = shape == "type test"
            ? new TypeTestPattern(HandBuiltModel.Node(), f.Engine, t) { MovesScrutinee = true }
            : new TuplePattern(HandBuiltModel.Node(), [], Tuple(f.Engine, f.Int32), null, t) { MovesScrutinee = true };

        Assert.True(Assert.Single(PatternBindings.Sites([Test(Ref(x), pattern)])).Moves);
    }

    [Fact]
    public void ASubpatternBindsANestedMemberAndOnlyAFieldPathReachesTheScrutinee()
    {
        var x = Local("x", f.Rig, OwnershipKind.Owned);
        var whole = Local("whole", f.Rig);
        var first = Local("first", f.Engine);
        var held = Local("held", f.Engine);
        var shown = new Property("Shown", f.Engine, DeclarationFragments.Public) { DeclaringType = f.Rig };
        var pattern = new PropertyPattern(HandBuiltModel.Node(), f.Rig,
        [
            new PropertySubpattern(HandBuiltModel.Node(), "First", new CatchAllPattern(HandBuiltModel.Node(), f.Engine, first), f.Engine, new FieldResult(f.First, f.Rig, [])),
            new PropertySubpattern(HandBuiltModel.Node(), "Shown", new CatchAllPattern(HandBuiltModel.Node(), f.Engine, held), f.Engine, new PropertyResult(shown, f.Rig, [])),
        ], whole);

        var sites = PatternBindings.Sites([Test(Ref(x), pattern)]).ToDictionary(site => site.Binding.Name);

        Assert.Equal((false, true), (sites["whole"].Nested, sites["whole"].ThroughFields));
        Assert.Equal((true, true), (sites["first"].Nested, sites["first"].ThroughFields));
        Assert.Equal((true, false), (sites["held"].Nested, sites["held"].ThroughFields));
    }

    [Theory]
    [InlineData("tuple element")]
    [InlineData("list element")]
    public void APositionalElementBindsANestedMemberNoFieldPathReaches(string shape)
    {
        var x = Local("x", f.Engine, OwnershipKind.Owned);
        var inner = Local("inner", f.Engine);
        var element = new CatchAllPattern(HandBuiltModel.Node(), f.Engine, inner);
        Pattern pattern = shape == "tuple element"
            ? new TuplePattern(HandBuiltModel.Node(), [element], Tuple(f.Engine), null, null)
            : new ListPattern(HandBuiltModel.Node(), [new ListPatternElement(element, IsSlice: false, f.Engine)], f.Engine);

        var site = Assert.Single(PatternBindings.Sites([Test(Ref(x), pattern)]));

        Assert.Equal((true, false), (site.Nested, site.ThroughFields));
    }

    [Fact]
    public void AConjunctionKeepsItsOperandsBindingTheWholeValue()
    {
        var x = Local("x", f.Engine, OwnershipKind.Owned);
        var e = Local("e", f.Engine);
        var both = new ConjunctionPattern(HandBuiltModel.Node(), f.Engine, [new TypeTestPattern(HandBuiltModel.Node(), f.Engine, null), new CatchAllPattern(HandBuiltModel.Node(), f.Engine, e)]);

        Assert.False(Assert.Single(PatternBindings.Sites([Test(Ref(x), both)])).Nested);
    }

    [Fact]
    public void ASwitchArmBindsItsSwitchScrutineeAtTheArm()
    {
        var x = Local("x", f.Engine, OwnershipKind.Owned);
        var e = Local("e", f.Engine);
        var arm = new SwitchArm(HandBuiltModel.Node(), new TypeTestPattern(HandBuiltModel.Node(), f.Engine, e), null, Number(1));
        var choice = new SwitchExpression(HandBuiltModel.Node(), Ref(x), [arm], f.Int32);

        var site = Assert.Single(PatternBindings.Sites([choice]));

        Assert.Same(arm, site.Test);
        Assert.Same(choice.Scrutinee, site.Scrutinee);
    }

    [Fact]
    public void ANarrowingIsATopLevelTypeTestMovingOrNot()
    {
        var x = Local("x", f.Rig, OwnershipKind.Owned);
        var tested = Local("tested", f.Rig);
        var moved = Local("moved", f.Rig);
        var whole = Local("whole", f.Rig);
        var first = Local("first", f.Engine);
        var subpattern = new PropertySubpattern(HandBuiltModel.Node(), "First", new TypeTestPattern(HandBuiltModel.Node(), f.Engine, first), f.Engine, new FieldResult(f.First, f.Rig, []));
        object[] nodes =
        [
            Test(Ref(x), new TypeTestPattern(HandBuiltModel.Node(), f.Rig, tested)),
            Test(Ref(x), new TypeTestPattern(HandBuiltModel.Node(), f.Rig, moved) { MovesScrutinee = true }),
            Test(Ref(x), new PropertyPattern(HandBuiltModel.Node(), f.Rig, [subpattern], whole)),
        ];

        Assert.Equal(["tested", "moved"], LocalOwnership.Narrowings(nodes).Select(narrowing => narrowing.Binding.Name));
    }

    [Fact]
    public void AMovingNamedTuplePatternIsADeclarationSiteOfAnOwnedLocal()
    {
        var t = Local("t", f.Engine);
        var moving = new TuplePattern(HandBuiltModel.Node(), [], Tuple(f.Engine, f.Int32), null, t) { MovesScrutinee = true };
        var lending = new TuplePattern(HandBuiltModel.Node(), [], Tuple(f.Engine, f.Int32), null, t);

        Assert.Equal("t", DeclarationSites.MovingPattern(moving)?.Name);
        Assert.Null(DeclarationSites.MovingPattern(lending));
    }

    [Theory]
    [InlineData("a failed binding", "Unjudged")]
    [InlineData("a refused declaration", "Unjudged")]
    [InlineData("a refused scrutinee", "Unjudged")]
    [InlineData("a refused move", "Unjudged")]
    [InlineData("a payload binding", "Unjudged")]
    [InlineData("a copyable binding", "Copy")]
    [InlineData("a nested binding", "Member")]
    [InlineData("a nested moving binding", "Member")]
    [InlineData("a moving binding", "Move")]
    [InlineData("a temporary scrutinee", "Owner")]
    [InlineData("a held scrutinee", "Lease")]
    public void TheFirstRowThatHoldsDecidesWhatABindingIs(string row, string expected)
    {
        var binding = row switch
        {
            "a failed binding" => new LocalVariable("b", f.Engine) { IsFailed = true },
            "a copyable binding" => Local("b", f.Int32),
            _ => Local("b", f.Engine),
        };
        var held = Ref(Local("x", f.Engine, OwnershipKind.Owned));
        var site = new PatternSite(binding, new TypeTestPattern(HandBuiltModel.Node(), f.Engine, binding), held, held,
            Nested: row.Contains("nested", StringComparison.Ordinal), Moves: row.Contains("moving", StringComparison.Ordinal))
        {
            Payload = row == "a payload binding",
        };
        var scrutiny = row switch
        {
            "a refused scrutinee" => new Scrutiny([], [], [], Whole: false, Refused: true),
            "a temporary scrutinee" => new Scrutiny([], [held], [], Whole: true, Refused: false),
            _ => new Scrutiny([held], [], [], Whole: false, Refused: false),
        };

        var role = PatternBindings.Role(site, scrutiny, declarationRefused: row == "a refused declaration", row == "a refused move" ? new MoveFault(Slot: true, "a slot") : null);

        Assert.Equal(expected, role.ToString());
    }

    [Theory]
    [InlineData("a local", "held")]
    [InlineData("this", "held")]
    [InlineData("a bare field", "held")]
    [InlineData("a field of a local", "held")]
    [InlineData("an assignment", "held")]
    [InlineData("a compound assignment", "held")]
    [InlineData("a ref local", "held")]
    [InlineData("a construction", "whole")]
    [InlineData("a clone no inference elides", "whole")]
    [InlineData("a call returning owned", "whole")]
    [InlineData("a selection of a construction and void", "whole")]
    [InlineData("a copyable local", "neutral")]
    [InlineData("a selection of a construction and a copyable local", "whole")]
    [InlineData("a field of a temporary", "carried")]
    [InlineData("a selection of a held value and a call", "mixed")]
    [InlineData("a property", "refused")]
    [InlineData("a call returning a shared reference", "refused")]
    public void EachLeafOfATestedValueIsHeldATemporaryNeutralOrRefused(string shape, string expected)
    {
        var x = Local("x", f.Engine, OwnershipKind.Owned);
        var y = Local("y", f.Engine, OwnershipKind.Owned);
        var rig = Local("rig", f.Rig, OwnershipKind.Owned);
        var n = Local("n", f.Int32, OwnershipKind.Owned);
        var alias = new LocalVariable("alias", f.Engine) { IsRef = true };
        var open = new Method("Open", f.Engine, [], new MemberModifiers { IsStatic = true, IsOwned = true });
        var share = new Method("Share", f.Engine, [], new MemberModifiers { IsStatic = true });
        var make = new Method("Make", f.Rig, [], new MemberModifiers { IsStatic = true, IsOwned = true });
        var shown = new Property("Shown", f.Engine, DeclarationFragments.Public) { DeclaringType = f.Rig };
        Expression scrutinee = shape switch
        {
            "a local" => Ref(x),
            "this" => This(f.Engine),
            "a bare field" => Read(f.First),
            "a field of a local" => Access(Ref(rig), f.First),
            "an assignment" => Assign(Ref(y), Ref(x)),
            "a compound assignment" => new CompoundAssignmentExpression(HandBuiltModel.Node(), Ref(y), BinaryOperatorKind.Add, Ref(x), f.Engine, null, IncrementForm.None),
            "a ref local" => Ref(alias),
            "a construction" => New(f.Engine),
            "a clone no inference elides" => new CloneExpression(HandBuiltModel.Node(), Ref(x)) { PendingFrom = x },
            "a call returning owned" => Call(open),
            "a selection of a construction and void" => Choice(New(f.Engine), new VoidLiteralExpression(HandBuiltModel.Node(), VoidReading.Absence, f.Void)),
            "a copyable local" => Ref(n),
            "a selection of a construction and a copyable local" => Choice(New(f.Engine), Ref(n)),
            "a field of a temporary" => Access(Call(make), f.First),
            "a selection of a held value and a call" => new CoalesceExpression(HandBuiltModel.Node(), Ref(x), Call(open), f.Engine),
            "a property" => new PropertyReferenceExpression(HandBuiltModel.Node(), shown, f.Engine),
            _ => Call(share),
        };

        var scrutiny = Temporaries.Of(scrutinee, local => ReferenceEquals(local, alias) ? Ref(x) : null);

        var found = scrutiny switch
        {
            { Refused: true } => "refused",
            { Whole: true } => "whole",
            { Held.Count: > 0, Carriers.Count: > 0 } => "mixed",
            { Held.Count: > 0 } => "held",
            { Carriers.Count: > 0 } => "carried",
            _ => "neutral",
        };
        Assert.Equal(expected, found);
    }

    [Fact]
    public void AFieldOfATemporaryIsCarriedByThatTemporary()
    {
        var make = new Method("Make", f.Rig, [], new MemberModifiers { IsStatic = true, IsOwned = true });
        var made = Call(make);

        var scrutiny = Temporaries.Of(Access(made, f.First), _ => null);

        Assert.Same(made, Assert.Single(scrutiny.Carriers));
    }

    [Theory]
    [InlineData("a temporary", null)]
    [InlineData("an owned local", null)]
    [InlineData("a candidate", null)]
    [InlineData("a refused leaf", "a slot")]
    [InlineData("a selection", "a selection, which names one of several values")]
    [InlineData("this", "the receiver")]
    [InlineData("the extension receiver", "the receiver")]
    [InlineData("a field its own Drop consumes", "a field; in its type's own 'Drop()', move it into an 'owned var' first")]
    [InlineData("a borrowed parameter", "a borrowed parameter")]
    [InlineData("a frozen local", "a frozen local")]
    [InlineData("a readonly ref parameter", "a readonly ref parameter")]
    [InlineData("a context binding", "a context binding")]
    [InlineData("a pattern variable", "a pattern variable, which lends its value")]
    [InlineData("a field of a lease", "a field reached through a lease")]
    public void AMovingPatternTakesOnlyWhatTheBodyOwnsOrATemporary(string source, string? fault)
    {
        var owned = Local("owned", f.Engine, OwnershipKind.Owned);
        var candidate = Local("candidate", f.Engine, infers: true);
        var receiver = Local("self", f.Engine);
        var lent = Local("lent", f.Engine);
        Expression leaf = source switch
        {
            "a temporary" or "a refused leaf" => New(f.Engine),
            "an owned local" or "a selection" => Ref(owned),
            "a candidate" => Ref(candidate),
            "a field its own Drop consumes" or "a field of a lease" => Access(This(f.Rig), f.First),
            "this" => This(f.Engine),
            "the extension receiver" => Ref(receiver),
            "a borrowed parameter" => Ref(Bound(Parameter("b", f.Engine, OwnershipKind.Borrowed))),
            "a frozen local" => Ref(Local("frozen", f.Engine, OwnershipKind.Frozen)),
            "a readonly ref parameter" => Ref(Bound(new Parameter("r", f.Engine, new ParameterModifier(IsReadonly: true, IsRef: true, OwnershipKind.Unrestricted)))),
            "a context binding" => Ref(new LocalVariable("installed", f.Engine) { IsContextBound = true }),
            _ => Ref(lent),
        };
        var t = Local("t", f.Engine);
        var site = new PatternSite(t, new TypeTestPattern(HandBuiltModel.Node(), f.Engine, t) { MovesScrutinee = true }, leaf, leaf, Nested: false, Moves: true);
        var scrutiny = source switch
        {
            "a temporary" => new Scrutiny([], [leaf], [], Whole: true, Refused: false),
            "a selection" => new Scrutiny([leaf], [New(f.Engine)], [], Whole: false, Refused: false),
            "a refused leaf" => new Scrutiny([leaf], [], [], Whole: false, Refused: false),
            _ => new Scrutiny([leaf], [], [], Whole: false, Refused: false),
        };
        var rights = new MoveRights(
            source == "a refused leaf" ? new HashSet<Expression>([leaf], ReferenceEqualityComparer.Instance) : new HashSet<Expression>(),
            local => ReferenceEquals(local, owned) || ReferenceEquals(local, candidate),
            field => source == "a field its own Drop consumes",
            local => ReferenceEquals(local, lent),
            local => ReferenceEquals(local, receiver));

        Assert.Equal(fault, PatternBindings.MoveSource(site, scrutiny, rights)?.Kind);
    }

    [Theory]
    [InlineData("an owned local", ThisTier.Owned)]
    [InlineData("a borrowed parameter", ThisTier.Borrowed)]
    [InlineData("a frozen parameter and a construction", ThisTier.Frozen)]
    [InlineData("a carrier", ThisTier.Owned)]
    [InlineData("nothing owned", ThisTier.None)]
    public void ALeaseIsReachedAtTheLeastTierOfWhatHoldsIt(string held, ThisTier expected)
    {
        var owned = Ref(Local("owned", f.Engine, OwnershipKind.Owned));
        var borrowed = Ref(Bound(Parameter("b", f.Engine, OwnershipKind.Borrowed)));
        var frozen = Ref(Bound(Parameter("z", f.Engine, OwnershipKind.Frozen)));
        var scrutiny = held switch
        {
            "an owned local" => new Scrutiny([owned], [], [], Whole: false, Refused: false),
            "a borrowed parameter" => new Scrutiny([borrowed], [], [], Whole: false, Refused: false),
            "a frozen parameter and a construction" => new Scrutiny([frozen], [New(f.Engine)], [], Whole: false, Refused: false),
            "a carrier" => new Scrutiny([], [New(f.Engine)], [], Whole: true, Refused: false),
            _ => new Scrutiny([], [], [Number(1)], Whole: false, Refused: false),
        };

        Assert.Equal(expected, PatternBindings.Reach(scrutiny, LocalOwnership.Empty, new ThisTiers()));
    }

    [Fact]
    public void ALeaseOfARootWithNoTierIsLeftToTheRuleThatRefusedIt()
    {
        var shared = Ref(Local("shared", f.Engine));

        Assert.Null(PatternBindings.Reach(new Scrutiny([shared], [], [], Whole: false, Refused: false), LocalOwnership.Empty, new ThisTiers()));
    }

    [Theory]
    [InlineData("a class", ThisTier.Owned, ThisTier.Borrowed)]
    [InlineData("a class", ThisTier.Frozen, ThisTier.Frozen)]
    [InlineData("a struct", ThisTier.Owned, ThisTier.Frozen)]
    [InlineData("a struct", ThisTier.Borrowed, ThisTier.Frozen)]
    [InlineData("a struct", ThisTier.ReadonlyRef, ThisTier.ReadonlyRef)]
    [InlineData("a class", ThisTier.None, ThisTier.None)]
    public void ALeaseIsCappedAtBorrowedAndAStructOneAtTheCopyCap(string kind, ThisTier reach, ThisTier expected)
    {
        IMistType type = kind == "a class" ? f.Engine : f.Margin;

        Assert.Equal(expected, PatternBindings.Cap(reach, type));
    }

    [Theory]
    [InlineData("an if condition", "then", "condition")]
    [InlineData("a conjunct of an if condition", "then", "condition")]
    [InlineData("a disjunct of an if condition", null, "condition")]
    [InlineData("a negated if condition", null, "condition")]
    [InlineData("a while condition", "body", "condition")]
    [InlineData("a for condition", "body", "condition")]
    [InlineData("a for iterator", null, "condition")]
    [InlineData("an arm guard", "arm", "arm")]
    [InlineData("a declaration", null, "block")]
    [InlineData("an expression lambda", null, "lambda")]
    public void AGuardedSiteIsEnteredWhereItsTestHoldsAndEndsWithItsConstruct(string place, string? guarded, string end)
    {
        var x = Local("x", f.Engine, OwnershipKind.Owned);
        var t = Local("t", f.Engine);
        var flag = Local("flag", f.Model.Type("Boolean"));
        var test = Test(Ref(x), new TypeTestPattern(HandBuiltModel.Node(), f.Engine, t));
        var body = HandBuiltModel.Block();
        Expression condition = place switch
        {
            "a conjunct of an if condition" => Logical(Ref(flag), BinaryOperatorKind.LogicalAnd, test),
            "a disjunct of an if condition" => Logical(Ref(flag), BinaryOperatorKind.LogicalOr, test),
            "a negated if condition" => new UnaryExpression(HandBuiltModel.Node(), UnaryOperatorKind.LogicalNot, test, f.Model.Type("Boolean")),
            _ => test,
        };
        var arm = new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), f.Engine, null), test, Number(1));
        var lambda = new LambdaExpression(HandBuiltModel.Node(), [], test, null, false, f.Model.Type("Boolean"));
        Statement statement = place switch
        {
            "a while condition" => new WhileStatement(test, body),
            "a for condition" => new ForStatement(null, test, null, body),
            "a for iterator" => new ForStatement(null, Ref(flag), test, body),
            "an arm guard" => Run(new SwitchExpression(HandBuiltModel.Node(), Ref(x), [arm], f.Int32)),
            "a declaration" => Declare(flag, test),
            "an expression lambda" => Run(lambda),
            _ => new IfStatement(condition, body, null),
        };
        var root = HandBuiltModel.Block(statement);
        var parents = OwnershipAnalyzer.Parents(root);
        var site = Assert.Single(PatternBindings.Sites([test]));

        object? named(string? name)
        {
            return name switch
            {
                null => null,
                "then" or "body" => body,
                "arm" => arm,
                "block" => root,
                "lambda" => test,
                _ => statement switch
                {
                    IfStatement branch => branch.Condition,
                    WhileStatement loop => loop.Condition,
                    ForStatement loop => loop.Condition,
                    _ => null,
                },
            };
        }

        Assert.Same(named(guarded), PatternBindings.Guarded(site, parents));
        Assert.Same(named(end), PatternBindings.ScopeEnd(site, parents));
        Assert.Same(named(guarded) ?? test, PatternBindings.EnterAt(site, parents));
    }

    [Fact]
    public void AnArmPatternIsGuardedByAndEndsWithItsArm()
    {
        var x = Local("x", f.Engine, OwnershipKind.Owned);
        var arm = new SwitchArm(HandBuiltModel.Node(), new TypeTestPattern(HandBuiltModel.Node(), f.Engine, Local("t", f.Engine)), null, Number(1));
        var root = HandBuiltModel.Block(Run(new SwitchExpression(HandBuiltModel.Node(), Ref(x), [arm], f.Int32)));
        var parents = OwnershipAnalyzer.Parents(root);
        var site = Assert.Single(PatternBindings.Sites(BodyWalker.DescendantsAndSelf(root)));

        Assert.Equal((arm, arm, arm), (PatternBindings.Guarded(site, parents), PatternBindings.ScopeEnd(site, parents), PatternBindings.EnterAt(site, parents)));
    }

    [Theory]
    [InlineData("a lease", "Held")]
    [InlineData("a field of a lease", "Held.First")]
    [InlineData("an owner", "temporary")]
    [InlineData("a mover", "temporary")]
    [InlineData("another value", "other")]
    public void AnArmResultRootedAtItsOwnBindingStandsForWhatTheBindingNames(string result, string expected)
    {
        var x = Local("Held", f.Rig, OwnershipKind.Owned);
        var other = Local("other", f.Rig, OwnershipKind.Owned);
        var t = Local("t", f.Rig);
        var arm = new SwitchArm(HandBuiltModel.Node(), new TypeTestPattern(HandBuiltModel.Node(), f.Rig, t), null, Ref(t));
        var sites = PatternBindings.Sites([new SwitchExpression(HandBuiltModel.Node(), Ref(x), [arm], f.Rig)]);
        Expression leaf = result switch
        {
            "a field of a lease" => Access(Ref(t), f.First),
            "another value" => Ref(other),
            _ => Ref(t),
        };
        var role = result switch
        {
            "an owner" => PatternRole.Owner,
            "a mover" => PatternRole.Move,
            _ => PatternRole.Lease,
        };

        var source = Assert.Single(ArmResults.Sources(arm, leaf, sites, new Scrutiny([Ref(x)], [], [], Whole: false, Refused: false), _ => role));

        Assert.Equal(expected, source.Temporary ? "temporary" : ReferenceEquals(source.Leaf, leaf) ? "other" : source.Place?.Display);
    }

    [Fact]
    public void AnArmResultOfALeaseOverACarrierIsThatTemporary()
    {
        var t = Local("t", f.Rig);
        var made = New(f.Rig);
        var arm = new SwitchArm(HandBuiltModel.Node(), new TypeTestPattern(HandBuiltModel.Node(), f.Rig, t), null, Ref(t));
        var sites = PatternBindings.Sites([new SwitchExpression(HandBuiltModel.Node(), made, [arm], f.Rig)]);

        var source = Assert.Single(ArmResults.Sources(arm, Ref(t), sites, new Scrutiny([], [made], [], Whole: true, Refused: false), _ => PatternRole.Lease));

        Assert.Equal((made, true), (source.Leaf, source.Temporary));
    }

    [Theory]
    [InlineData(new[] { "Next", "Next" }, "n.Next")]
    [InlineData(new[] { "Next", "Value", "Next" }, "n.Next.Value")]
    [InlineData(new[] { "Next", "Value" }, "n.Next.Value")]
    public void APathRepeatingAFieldIsCutAtTheRepetition(string[] path, string expected)
    {
        var node = Class("Node", new MemberModifiers { IsOwned = true });
        var fields = new Dictionary<string, Field> { ["Next"] = Hold(node, "Next", node), ["Value"] = Hold(node, "Value", node) };
        var place = path.Aggregate(Place.Of(Local("n", node, OwnershipKind.Owned)), (current, name) => current.Child(fields[name]));

        Assert.Equal(expected, Anchors.Cut(place).Display);
    }

    private IsPatternExpression Test(Expression scrutinee, Pattern pattern)
    {
        return new IsPatternExpression(HandBuiltModel.Node(), scrutinee, pattern, f.Model.Type("Boolean"));
    }

    private BinaryExpression Logical(Expression left, BinaryOperatorKind kind, Expression right)
    {
        return new BinaryExpression(HandBuiltModel.Node(), left, kind, right, f.Model.Type("Boolean"));
    }

    private SwitchExpression Choice(Expression first, Expression second)
    {
        var x = Local("selector", f.Int32);
        return new SwitchExpression(HandBuiltModel.Node(), Ref(x),
        [
            new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), f.Int32, null), null, first),
            new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), f.Int32, null), null, second),
        ], f.Engine);
    }

    private LiteralExpression Number(long value)
    {
        return HandBuiltModel.Literal(f.Int32, value);
    }
}