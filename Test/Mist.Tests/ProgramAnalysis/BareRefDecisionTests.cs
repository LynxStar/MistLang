using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LendFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class BareRefDecisionTests
{
    private readonly UsesFragments f = new();

    [Theory]
    [InlineData("owned local", "ref", "PassedByRef")]
    [InlineData("owned local", "out", "PassedByRef")]
    [InlineData("owned parameter", "ref", "PassedByRef")]
    [InlineData("owned field of an owner", "ref", "PassedByRef")]
    [InlineData("owned field under a borrow", "ref", "PassedByRef")]
    [InlineData("field of this", "ref", "PassedByRef")]
    [InlineData("owned struct", "ref", "PassedByRef")]
    [InlineData("owned local", "readonly ref", "LiveView")]
    [InlineData("owned local", "borrowed", "Borrow")]
    [InlineData("owned local", "owned", "Move")]
    [InlineData("owned local", "plain", "Shared")]
    [InlineData("borrowed parameter", "ref", "PassedByRef")]
    [InlineData("copyable field of an owner", "ref", "Borrow")]
    [InlineData("ordinary local", "ref", null)]
    [InlineData("ordinary static field", "ref", null)]
    public void TheArgumentPositionUsesTheStorageItsTierPermits(string shape, string tier, string? expected)
    {
        var value = Argument(shape);
        var parameter = new Parameter("parameter", tier == "plain" ? f.Top : value.Type, Tier(tier));
        var target = f.Static("Call", f.F.Int32, parameter);
        var view = new BodyView(new FlowGraphs(), _ => Holder.Owner, Holder.Owner, _ => null, Signatures.Empty, f.F.Clones());

        var calls = UsesTable.CallOf(target, MemberSignature.Nothing, null, [new UsesTable.CallArgument(value, parameter)], target, view);
        var outcomes = calls.SelectMany(call => call.Refused.Select(refusal => refusal.Reason.ToString())
            .Concat(call.Uses.Select(use => use.Action.ToString())));

        Assert.Equal(expected is null ? [] : [expected], outcomes);
    }

    private Expression Argument(string shape)
    {
        var owner = new LocalVariable("owner", f.Gauge);
        var ordinary = HandBuiltModel.Class("Ordinary");
        return shape switch
        {
            "owned parameter" => Ref(Parameter("value", f.F.Engine, Tier("owned"))),
            "borrowed parameter" => Ref(Parameter("value", f.F.Engine, Tier("borrowed"))),
            "owned field of an owner" => Access(Ref(owner), f.Inner),
            "owned field under a borrow" => Access(Ref(Parameter("owner", f.Gauge, Tier("borrowed"))), f.Inner),
            "copyable field of an owner" => Access(Ref(owner), f.V),
            "field of this" => new FieldReferenceExpression(HandBuiltModel.Node(), f.Inner),
            "owned struct" => Ref(new LocalVariable("blade", f.Blade)),
            "ordinary local" => Ref(new LocalVariable("ordinary", ordinary)),
            "ordinary static field" => Static(Member(HandBuiltModel.Class("Store"), "Cell", ordinary, isStatic: true)),
            _ => Ref(new LocalVariable("value", f.F.Engine)),
        };
    }
}