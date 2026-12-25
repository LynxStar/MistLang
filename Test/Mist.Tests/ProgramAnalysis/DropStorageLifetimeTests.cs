using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class DropStorageLifetimeTests
{
    private readonly LifetimeFragments f = new();

    [Theory]
    [InlineData(false, "handoff", false)]
    [InlineData(true, "handoff", false)]
    [InlineData(false, "replace", true)]
    [InlineData(true, "replace", true)]
    [InlineData(false, "branch", true)]
    [InlineData(true, "branch", true)]
    [InlineData(false, "return", false)]
    [InlineData(true, "return", false)]
    [InlineData(false, "repeat", true)]
    [InlineData(true, "repeat", true)]
    [InlineData(false, "propagate", true)]
    [InlineData(true, "propagate", true)]
    [InlineData(false, "drop", true)]
    [InlineData(true, "drop", true)]
    public void ARelevantSlotsReleaseFollowsHandoffsAndSuccessfulStores(bool property, string path, bool owes)
    {
        var (slot, read) = Slot(property);
        var take = new Method("Take", f.Void, [new Parameter("value", f.Shared)], new MemberModifiers { IsStatic = true });
        var passed = read();
        var handoff = Run(f.Call(take, passed));
        var write = new AssignmentExpression(HandBuiltModel.Node(), read(), f.New(7, f.Shared), f.Shared);
        var passedAgain = read();
        var result = new ResultModel();
        var attempt = new Method("Attempt", result.Result(f.Int32, result.Text), [], new MemberModifiers { IsStatic = true });
        var body = path switch
        {
            "replace" => HandBuiltModel.Block(handoff, Run(write)),
            "branch" => HandBuiltModel.Block(handoff, f.If(HandBuiltModel.Block(Run(write)))),
            "return" => HandBuiltModel.Block(handoff, new ReturnStatement(null, f.Void), Run(write)),
            "repeat" => HandBuiltModel.Block(handoff, Run(write), Run(f.Call(take, passedAgain))),
            "propagate" => HandBuiltModel.Block(handoff, Run(write), Run(result.Propagate(f.Call(attempt), attempt.ReturnType))),
            "drop" => HandBuiltModel.Block(Run(DropOf(read()))),
            _ => HandBuiltModel.Block(handoff),
        };
        var drop = f.HolderDrop(body);

        var plan = LocalLifetimes.Plan(body, drop, f.Holder);

        Assert.True(plan.Covers(slot));
        Assert.Equal(owes, plan.ReleaseOf(slot) != LifetimeRelease.None);
        if(path != "drop")
        {
            Assert.False(plan.Replaces(write, out _));
        }

        if(path is "replace" or "branch" or "propagate" or "repeat")
        {
            Assert.Equal(LifetimeRelease.Guarded, plan.ReleaseOf(slot));
            Assert.Contains(plan.MarksAfter(passed), mark => ReferenceEquals(mark.Owner, slot) && !mark.Owned);
            Assert.Contains(plan.MarksAfter(write), mark => ReferenceEquals(mark.Owner, slot) && mark.Owned);
        }

        if(path == "repeat")
        {
            Assert.Contains(plan.MarksAfter(passedAgain), mark => ReferenceEquals(mark.Owner, slot) && !mark.Owned);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AThrowBeforeTheHandoffStillOwesTheHeldSlot(bool property)
    {
        var (slot, read) = Slot(property);
        var take = new Method("Take", f.Void, [new Parameter("value", f.Shared)], new MemberModifiers { IsStatic = true });
        var body = HandBuiltModel.Block(Run(f.Call(f.Risky)), Run(f.Call(take, read())));
        var drop = f.HolderDrop(body);

        Assert.Equal(LifetimeRelease.Guarded, LocalLifetimes.Plan(body, drop, f.Holder).ReleaseOf(slot));
    }

    private (object Slot, Func<Expression> Read) Slot(bool property)
    {
        if(property)
        {
            var note = new Property("Kept", f.Shared, default)
            {
                DeclaringType = f.Holder,
                Getter = new PropertyAccessor { IsAuto = true },
                Setter = new PropertyAccessor { IsAuto = true },
            };
            f.Holder.PropertiesList.Add(note);
            return (note, () => new PropertyReferenceExpression(HandBuiltModel.Node(), note));
        }

        var field = new Field("Kept", f.Shared, default, default) { DeclaringType = f.Holder };
        f.Holder.FieldsList.Add(field);
        return (field, () => Ref(field));
    }
}