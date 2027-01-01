using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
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
        Assert.Equal([made], LentValues.Of(new FlowGraphs(), f.Call(f.Peek, Yielding(mixed))).Select(lent => lent.Value));
        Assert.Empty(LentValues.Of(new FlowGraphs(), f.Call(f.Take, Yielding(mixed))));
    }

    [Fact]
    public void ACallLentAResultOfTheNameHoldsTheValueTheArmOwnsAndNeverAnotherLocal()
    {
        var shapes = new ResultModel();
        var type = shapes.Result(f.Token, shapes.Text);
        var read = new Method("Read", f.Void, [new Parameter("r", type, new ParameterModifier(false, false, OwnershipKind.Frozen))], new MemberModifiers { IsStatic = true })
        { DeclaringType = f.Sink };

        var owning = Yielding(made);

        Assert.Equal([Assert.Single(owning.Arms).Result], LentValues.Of(new FlowGraphs(), f.Call(read, wrap(owning))).Select(lent => lent.Value));
        Assert.Empty(LentValues.Of(new FlowGraphs(), f.Call(read, wrap(Yielding(Ref(source))))));

        ResultConstructionExpression wrap(Expression payload)
        {
            return new ResultConstructionExpression(HandBuiltModel.Node(), payload, type, ResultCase.Success);
        }
    }

    [Fact]
    public void AMemberCalledOnTheNameHoldsTheTemporaryAndNeverTheLocal()
    {
        Assert.Equal([made], LentValues.HeldReceiver(new FlowGraphs(), f.CallOn(Yielding(mixed), conditional: false)));
        Assert.Empty(LentValues.HeldReceiver(new FlowGraphs(), f.CallOn(Yielding(Ref(source)), conditional: false)));
    }

    [Fact]
    public void ANameLentThroughAnotherArmReachesTheSameTemporaryOnce()
    {
        Assert.Equal([made], PatternBindings.LentTemporaries(new FlowGraphs(), Yielding(Yielding(mixed))));
    }

    [Fact]
    public void ANameItsArmOwnsIsNoLentTemporary()
    {
        var owner = f.Local("e");
        var pattern = new TypeTestPattern(HandBuiltModel.Node(), f.Token, owner) { MovesScrutinee = true };

        Assert.Empty(PatternBindings.LentTemporaries(new FlowGraphs(), Choosing(f.New(2), new SwitchArm(HandBuiltModel.Node(), pattern, null, Ref(owner)))));
        Assert.Empty(PatternBindings.LentTemporaries(new FlowGraphs(), made));
    }

    [Fact]
    public void AnOwnedFieldReadThroughTheNameHoldsTheTemporaryAndACopiedFieldLeavesItToTheSwitch()
    {
        f.Holder.MethodsList.Add(new Method("Drop", f.Void, [], default) { DeclaringType = f.Holder });
        var count = new Field("Count", f.Int32, OwnershipKind.Unrestricted, default) { DeclaringType = f.Holder };
        var holder = Fresh(f.Holder);
        var selection = new SwitchExpression(HandBuiltModel.Node(), f.Condition(),
            [Arm(f.Local("t", f.Boolean), holder), Arm(f.Local("u", f.Boolean), Ref(f.Local("kept", f.Holder, OwnershipKind.Owned)))], f.Holder);

        Assert.Equal([holder], LentValues.HeldReceiver(new FlowGraphs(), f.CallOn(Reading(selection, f.First), conditional: false)));
        Assert.Empty(PatternBindings.LentTemporaries(new FlowGraphs(), Reading(selection, count)));
    }

    private SwitchExpression Reading(Expression scrutinee, Field field)
    {
        var name = f.Local("b", f.Holder);
        var read = new MemberAccessExpression(HandBuiltModel.Node(), Ref(name), field.Name, field.Type, member: new FieldResult(field, f.Holder, []));
        return new SwitchExpression(HandBuiltModel.Node(), scrutinee, [Arm(name, read)], field.Type);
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