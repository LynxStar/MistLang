using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

// The temporary behind a name an arm lends is a temporary of the call that is given the name (ownership-v3 21.9).
[Trait("Tier", "1")]
public sealed class LentArmTemporaryTests
{
    private readonly LifetimeFragments f = new();
    private readonly NewExpression made;
    private readonly LocalVariable source;
    private readonly SwitchExpression mixed;

    public LentArmTemporaryTests()
    {
        made = f.New(1);
        source = f.Local("source", f.Token, OwnershipKind.Owned);
        mixed = Choosing(f.Condition(), Arm(f.Local("t", f.Boolean), made), Arm(f.Local("u", f.Boolean), Ref(source)));
    }

    [Fact]
    public void ACallLentTheNameHoldsTheTemporaryAndNeverTheLocal()
    {
        Assert.Equal([made], LentValues.Of(f.Call(f.Peek, Yielding(mixed))).Select(lent => lent.Value));
        Assert.Empty(LentValues.Of(f.Call(f.Take, Yielding(mixed))));
    }

    [Fact]
    public void AMemberCalledOnTheNameHoldsTheTemporaryAndNeverTheLocal()
    {
        Assert.Equal([made], LentValues.HeldReceiver(f.CallOn(Yielding(mixed), conditional: false)));
        Assert.Empty(LentValues.HeldReceiver(f.CallOn(Yielding(Ref(source)), conditional: false)));
    }

    [Fact]
    public void ANameLentThroughAnotherArmReachesTheSameTemporaryOnce()
    {
        Assert.Equal([made], PatternBindings.LentTemporaries(Yielding(Yielding(mixed))));
    }

    [Fact]
    public void ANameItsArmOwnsIsNoLentTemporary()
    {
        var owner = f.Local("e");
        var pattern = new TypeTestPattern(HandBuiltModel.Node(), f.Token, owner) { MovesScrutinee = true };

        Assert.Empty(PatternBindings.LentTemporaries(Choosing(f.New(2), new SwitchArm(HandBuiltModel.Node(), pattern, null, Ref(owner)))));
        Assert.Empty(PatternBindings.LentTemporaries(made));
    }

    private SwitchExpression Yielding(Expression scrutinee)
    {
        var name = f.Local("e");
        return Choosing(scrutinee, Arm(name, Ref(name)));
    }

    private SwitchExpression Choosing(Expression scrutinee, params SwitchArm[] arms)
    {
        return new SwitchExpression(HandBuiltModel.Node(), scrutinee, arms, f.Token);
    }

    private static SwitchArm Arm(LocalVariable name, Expression result)
    {
        return new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), name.Type, name), null, result);
    }
}