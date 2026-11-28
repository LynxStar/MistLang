using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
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
}