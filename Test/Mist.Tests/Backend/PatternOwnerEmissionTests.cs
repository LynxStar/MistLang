using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class PatternOwnerEmissionTests
{
    private readonly LifetimeFragments f = new();

    [Fact]
    public void AnArmTakesTheValueAfterItsGuardAndReleasesItWhenItsResultIsMade()
    {
        var x = f.Local("x");
        var t = f.Local("t");
        var taking = new SwitchArm(HandBuiltModel.Node(), new TypeTestPattern(HandBuiltModel.Node(), f.Token, t) { MovesScrutinee = true }, f.Condition(), HandBuiltModel.Literal(f.Int32, 1));
        var otherwise = new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), f.Token, null), null, HandBuiltModel.Literal(f.Int32, 0));
        var choice = new SwitchExpression(HandBuiltModel.Node(), Ref(x), [taking, otherwise], f.Int32);

        var emitted = Emitted(HandBuiltModel.Block(Declare(x, f.New(1)), Declare(f.Local("r", f.Int32), choice)));

        Assert.Matches(@"var (?<to>__e\d+) = false;\s*int r = x switch \{ Token t when flag && MistOwnership\.Handing\(ref \k<to>, ref (?<from>__e\d+)\) => MistOwnership\.Ending<int, Token>\(1, t, ref \k<to>, static (?<v>__e\d+) => \{ \k<v>\.Drop\(\); \}\), var _ => 0 \};", emitted);
        Assert.Contains("if (__e1)", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void ATestNoBranchGuardsTakesTheValueAsItMatchesAndItsStatementReleasesIt()
    {
        var x = f.Local("x");
        var t = f.Local("t");
        var test = f.Both(f.Moving(Ref(x), t), f.Condition());

        var emitted = Emitted(HandBuiltModel.Block(Declare(x, f.New(1)), Declare(f.Local("ok", f.Boolean), test), Run(f.Call(f.Risky))));

        Assert.Matches(
            @"var (?<to>__e\d+) = false;\s*Token (?<held>__e\d+) = default!;\s*try\s*\{\s*bool ok = \(x is Token t && MistOwnership\.Bound\(t, out \k<held>\) && MistOwnership\.Handing\(ref \k<to>, ref (?<from>__e\d+)\)\) && flag;[\s\S]*finally\s*\{\s*if \(\k<to>\)\s*\{\s*\k<to> = false; \k<held>\.Drop\(\);",
            emitted);
    }

    [Theory]
    [InlineData("while")]
    [InlineData("for")]
    public void ATestNoBranchGuardsInALoopConditionReleasesWhatItTookAtTheEndOfEachIteration(string loop)
    {
        var t = f.Local("t");
        var test = f.Either(f.Moving(f.Call(f.Make), t), f.Condition());
        var body = HandBuiltModel.Block(Run(f.Call(f.Risky)));
        Statement repeated = loop == "while" ? new WhileStatement(test, body) : new ForStatement(null, test, null, body);

        var emitted = Emitted(HandBuiltModel.Block(repeated));

        Assert.Matches(
            @"var (?<to>__e\d+) = false;\s*Token (?<held>__e\d+) = default!;[\s\S]*while \([\s\S]*MistOwnership\.Bound\(t, out \k<held>\) && MistOwnership\.Handing\(ref \k<to>, ref (?<from>__e\d+)\)[\s\S]*Sink\.Risky\(\);[\s\S]*?finally\s*\{[\s\S]*?if \(\k<to>\)\s*\{\s*\k<to> = false;\s*\k<held>\.Drop\(\);[\s\S]*?\}\s*\}\s*\}[\s\S]*finally[\s\S]*\k<held>\.Drop\(\);",
            emitted);
    }

    [Fact]
    public void ATestOfAUnionNoBranchGuardsTakesTheValueAsItMatchesAndLaterUsesNameWhatItTook()
    {
        var x = f.Local("x", f.TokenOrText);
        var t = f.Local("t");
        var test = f.Both(f.Moving(Ref(x), t), f.Call(f.Peek, Ref(t)));

        var emitted = Emitted(HandBuiltModel.Block(Declare(x, f.New(1)), Declare(f.Local("ok", f.Boolean), test)));

        Assert.Matches(@"is Token t && MistOwnership\.Bound\(t, out (?<held>__e\d+)\) && MistOwnership\.Handing\(ref (?<to>__e\d+), ref (?<from>__e\d+)\)\)[\s\S]*Sink\.Peek\(\k<held>\);", emitted);
    }

    [Fact]
    public void ABindingHandedOnBeforeItsBranchOnlyClearsTheHoldersFlagThere()
    {
        var x = f.Local("x");
        var t = f.Local("t");
        var eat = new Method("Eat", f.Boolean, [Tiered("t", f.Token)], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        var condition = f.Both(f.Moving(Ref(x), t), f.Call(eat, Ref(t)));

        var emitted = Emitted(HandBuiltModel.Block(Declare(x, f.New(1)), When(condition, HandBuiltModel.Block())));

        Assert.Matches(@"if \(x is Token t && Sink\.Eat\(MistOwnership\.Handed\(t, ref (?<from>__e\d+)\)\)\)\s*\{\s*MistOwnership\.Handed\(true, ref \k<from>\);\s*\}", emitted);
    }

    [Fact]
    public void ASlotBorrowBeforeTheBranchHandsTheValueOverWhereItIsMade()
    {
        var x = f.Local("x");
        var t = f.Local("t");
        var condition = f.Both(f.Moving(Ref(x), t), f.Call(Renew(), Ref(t)));

        var emitted = Emitted(HandBuiltModel.Block(Declare(x, f.New(1)), When(condition, HandBuiltModel.Block())));

        Assert.Matches(
            @"var (?<to>__e\d+) = false;\s*Token (?<held>__e\d+) = default!;\s*try\s*\{\s*if \(\(x is Token t && MistOwnership\.Bound\(t, out \k<held>\)\) && Sink\.Renew\(MistOwnership\.HandingRef\(ref \k<held>, ref \k<to>, ref (?<from>__e\d+)\)\)\)[\s\S]*finally\s*\{\s*if \(\k<to>\)\s*\{\s*\k<to> = false; \k<held>\.Drop\(\);",
            emitted);
    }

    [Fact]
    public void AGuardThatChangesItsArmsBindingReleasesItWhenTheGuardFails()
    {
        var x = f.Local("x");
        var t = f.Local("t");
        var taking = new SwitchArm(HandBuiltModel.Node(), new TypeTestPattern(HandBuiltModel.Node(), f.Token, t) { MovesScrutinee = true }, f.Call(Renew(), Ref(t)), HandBuiltModel.Literal(f.Int32, 1));
        var otherwise = new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), f.Token, null), null, HandBuiltModel.Literal(f.Int32, 0));
        var choice = new SwitchExpression(HandBuiltModel.Node(), Ref(x), [taking, otherwise], f.Int32);

        var emitted = Emitted(HandBuiltModel.Block(Declare(x, f.New(1)), Declare(f.Local("r", f.Int32), choice)));

        Assert.Matches(
            @"Token t when MistOwnership\.Kept\(Sink\.Renew\(MistOwnership\.HandingRef\(ref t, ref (?<to>__e\d+), ref (?<from>__e\d+)\)\), t, ref \k<to>, static (?<v>__e\d+) => \{ \k<v>\.Drop\(\); \}\) && MistOwnership\.Handing\(ref \k<to>, ref \k<from>\) =>",
            emitted);
    }

    [Theory]
    [InlineData("an owned local")]
    [InlineData("a temporary")]
    public void AnArmWhoseResultIsItsOwnBindingClearsTheBindingsFlag(string scrutinee)
    {
        var x = f.Local("x");
        var v = f.Local("v");
        var moving = new TypeTestPattern(HandBuiltModel.Node(), f.Token, v) { MovesScrutinee = scrutinee == "an owned local" };
        var taking = new SwitchArm(HandBuiltModel.Node(), moving, null, Ref(v));
        var otherwise = new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), f.Token, null), null, f.New(2));
        var choice = new SwitchExpression(HandBuiltModel.Node(), scrutinee == "an owned local" ? Ref(x) : f.Call(f.Make), [taking, otherwise], f.Token);

        var emitted = Emitted(HandBuiltModel.Block(Declare(x, f.New(1)), Declare(f.Local("y", f.Token, OwnershipKind.Owned), choice), Run(f.Call(f.Take, Ref(x)))));

        Assert.Matches(@"MistOwnership\.Ending<Token, Token>\(MistOwnership\.Handed\(v, ref (?<to>__e\d+)\), v, ref \k<to>, static", emitted);
    }

    [Theory]
    [InlineData("a replace value")]
    [InlineData("an unused replace value")]
    [InlineData("a with value")]
    [InlineData("a named with value")]
    public void AnArmWhoseResultIsItsOwnBindingHandsItToTheReplaceOrWithThatTakesIt(string position)
    {
        var x = f.Local("x");
        var slot = f.Local("s", f.Token, OwnershipKind.Owned);
        var v = f.Local("v");
        var taking = new SwitchArm(HandBuiltModel.Node(), new TypeTestPattern(HandBuiltModel.Node(), f.Token, v) { MovesScrutinee = true }, null, Ref(v));
        var otherwise = new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), f.Token, null), null, f.New(2));
        var choice = new SwitchExpression(HandBuiltModel.Node(), Ref(x), [taking, otherwise], f.Token);
        var replace = new ReplaceExpression(HandBuiltModel.Node(), Ref(slot), choice, f.Token);
        Statement taker = position switch
        {
            "a replace value" => Declare(f.Local("old", f.Token, OwnershipKind.Owned), replace),
            "an unused replace value" => Run(replace),
            "a with value" => With(choice, HandBuiltModel.Block()),
            _ => With(choice, HandBuiltModel.Block(), f.Local("c", f.Token)),
        };

        var emitted = Emitted(HandBuiltModel.Block(Declare(x, f.New(1)), Declare(slot, f.New(3)), taker, Run(f.Call(f.Take, Ref(x))), Run(f.Call(f.Take, Ref(slot)))));

        if(position.Contains("replace", StringComparison.Ordinal))
        {
            Assert.Matches(@"MistOwnership\.Ending<Token, Token>\(MistOwnership\.Handed\(v, ref (?<to>__e\d+)\), v, ref \k<to>, static", emitted);
        }
        else
        {
            Assert.Matches(@"Token v when true && MistOwnership\.Handing\(ref __e\d+, ref __e\d+\) => v, var _ => new Token\(2\) \};\s*MistContext\.Push<Token>\((?<held>\w+)\);[\s\S]*MistContext\.Pop<Token>\(\);\s*\k<held>\.Drop\(\);", emitted);
        }
    }

    [Theory]
    [InlineData("a replace value")]
    [InlineData("a with value")]
    public void AnArmWhoseResultIsItsAffineBindingYieldsItToTheReplaceOrWithWithoutReleasingIt(string position)
    {
        var x = f.Local("x", f.Once);
        var slot = f.Local("s", f.Once, OwnershipKind.Owned);
        var v = f.Local("v", f.Once);
        var taking = new SwitchArm(HandBuiltModel.Node(), new TypeTestPattern(HandBuiltModel.Node(), f.Once, v) { MovesScrutinee = true }, null, Ref(v));
        var otherwise = new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), f.Once, null), null, f.New(2, f.Once));
        var choice = new SwitchExpression(HandBuiltModel.Node(), Ref(x), [taking, otherwise], f.Once);
        Statement taker = position == "a replace value"
            ? Declare(f.Local("old", f.Once, OwnershipKind.Owned), new ReplaceExpression(HandBuiltModel.Node(), Ref(slot), choice, f.Once))
            : With(choice, HandBuiltModel.Block());

        var emitted = Emitted(HandBuiltModel.Block(Declare(x, f.New(1, f.Once)), Declare(slot, f.New(3, f.Once)), taker));

        Assert.DoesNotContain("MistOwnership.Ending", emitted, StringComparison.Ordinal);
        Assert.Matches(
            position == "a replace value"
                ? @"Once old = MistExchange\.Replace<Once>\(x switch \{ Once v => v, var _ => new Once\(2\) \}, ref s\);"
                : @"var (?<held>__e\d+) = x switch \{ Once v => v, var _ => new Once\(2\) \};\s*MistContext\.Push<Once>\(\k<held>\);[\s\S]*MistContext\.Pop<Once>\(\);\s*\k<held>\.Drop\(\);",
            emitted);
    }

    [Fact]
    public void AnArmWhoseResultIsARelevantParametersBindingLeavesTheReplaceItsHoldersOwnRelease()
    {
        var holder = HandBuiltModel.Class("Ops");
        var parameter = DeclarationFragments.Parameter(holder, new Scope(null), "T");
        parameter.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Relevant));
        var make = new Method("Make", parameter, [], new MemberModifiers { IsStatic = true, IsOwned = true }) { DeclaringType = f.Sink };
        var x = Owned("x", parameter);
        var slot = Owned("s", parameter);
        var v = new LocalVariable("v", parameter);
        var taking = new SwitchArm(HandBuiltModel.Node(), new TypeTestPattern(HandBuiltModel.Node(), parameter, v) { MovesScrutinee = true }, null, Ref(v));
        var otherwise = new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), parameter, null), null, f.Call(make));
        var choice = new SwitchExpression(HandBuiltModel.Node(), Ref(x), [taking, otherwise], parameter);
        var body = HandBuiltModel.Block(Declare(x, f.Call(make)), Declare(slot, f.Call(make)), Declare(Owned("old", parameter), new ReplaceExpression(HandBuiltModel.Node(), Ref(slot), choice, parameter)));
        var method = new Method("L", f.Void, [], new MemberModifiers { IsStatic = true }) { DeclaringType = holder, Body = body };
        holder.MethodsList.Add(method);

        var emitted = EmittedMethod(method, holder);

        Assert.Matches(@"T old = MistOwnership\.Taken\(MistExchange\.Replace<T>\(x switch \{ T v => v, var _ => Sink\.Make\(\) \}, ref s\), ref __e\d+\);", emitted);
        Assert.DoesNotContain("MistOwnership.Ending", emitted, StringComparison.Ordinal);
        Assert.Contains("MistOwnership.Released(x);", emitted, StringComparison.Ordinal);
    }

    private static LocalVariable Owned(string name, IMistType type)
    {
        return new LocalVariable(name, type) { Ownership = OwnershipKind.Owned, WrittenOwnership = OwnershipKind.Owned };
    }

    private Method Renew()
    {
        var slot = new Parameter("t", f.Token, new ParameterModifier(IsReadonly: false, IsRef: true, OwnershipKind.Borrowed)) { DeclarationNode = DeclarationFragments.At<ParameterNode>(0) };
        var renew = new Method("Renew", f.Boolean, [slot], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        f.Sink.MethodsList.Add(renew);
        return renew;
    }
}