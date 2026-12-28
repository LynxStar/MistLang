using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class InitializerExitLifetimeTests
{
    private readonly LifetimeFragments f = new();
    private readonly ResultModel shapes = new();
    private readonly ClassType crate;
    private readonly Constructor constructor;
    private readonly Field spare;
    private readonly Field number;

    public InitializerExitLifetimeTests()
    {
        crate = HandBuiltModel.Class("Crate");
        crate.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Linear };
        crate.MethodsList.Add(new Method("Drop", f.Void, [], default) { DeclaringType = crate });
        constructor = new Constructor("Crate", crate, [new Parameter("t", f.Token)], default) { DeclaringType = crate };
        crate.ConstructorsList.Add(constructor);
        spare = new Field("Spare", f.Token, OwnershipKind.Owned, default) { DeclaringType = crate };
        number = new Field("Number", f.Int32, OwnershipKind.Unrestricted, default) { DeclaringType = crate };
        crate.FieldsList.AddRange([spare, number]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AFreshArgumentIsHeldOnlyWhereAnEntryCanLeave(bool leaves)
    {
        var fresh = f.New(1);
        var body = HandBuiltModel.Block(Declare(f.Local("made", crate), Create(fresh, (number, leaves ? Propagated() : f.Call(f.Risky)))));
        var plan = LocalLifetimes.Plan(new FlowGraphs(), body);

        Assert.Equal(leaves, plan.HoldsOperand(fresh));
        Assert.Equal(leaves ? [new LifetimeMark(fresh, Owned: false, AtArgument: true)] : [], plan.MarksAfter(fresh, atArgument: true));
        Assert.Equal(leaves, PurityJudge.ExitDrops(new FlowGraphs(), body, member: null).Any(exit => exit.Name == "held operand"));
    }

    [Fact]
    public void ANamedArgumentIsHandedOnWhereTheConstructorTakesIt()
    {
        var t = f.Local("t");
        var argument = Ref(t);
        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(Declare(t, f.New(1)), Declare(f.Local("made", crate), Create(argument, (number, Propagated())))));

        Assert.Empty(plan.MarksAfter(argument));
        Assert.Equal([new LifetimeMark(t, Owned: false, AtArgument: true)], plan.MarksAfter(argument, atArgument: true));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AFreshEntryIsHeldOnlyWhereALaterEntryCanLeave(bool leavesLater)
    {
        var fresh = f.New(1);
        (Field, Expression)[] entries = leavesLater ? [(spare, fresh), (number, Propagated())] : [(number, Propagated()), (spare, fresh)];
        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(Declare(f.Local("made", crate), Create(f.New(2), entries))));

        Assert.Equal(leavesLater, plan.HoldsOperand(fresh));
    }

    [Fact]
    public void ANamedLeafOfASelectionIsHandedOnWhereTheConstructorTakesIt()
    {
        var t = f.Local("t");
        var leaf = Ref(t);
        var argument = f.Selected("switch", leaf, f.New(2));
        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(Declare(t, f.New(1)), Declare(f.Local("made", crate), Create(argument, (number, Propagated())))));

        Assert.Empty(plan.MarksAfter(leaf));
        Assert.Contains(plan.MarksAfter(argument, atArgument: true), mark => ReferenceEquals(mark.Owner, t) && mark.Choice is not null);
    }

    private NewExpression Create(Expression argument, params (Field Field, Expression Value)[] entries)
    {
        return new NewExpression(HandBuiltModel.Node(), crate, [argument], constructor,
            [.. entries.Select(entry => new ObjectInitializerAssignment(HandBuiltModel.Node(), entry.Field.Name, entry.Value, entry.Field.Type,
                member: new FieldResult(entry.Field, crate, [])))], [f.Token]);
    }

    private ResultPropagationExpression Propagated()
    {
        var result = shapes.Result(shapes.Integer, shapes.Text);
        return shapes.Propagate(Ref(f.Local("outcome", result)), result);
    }
}