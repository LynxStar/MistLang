using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LendFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class RefAliasDecisionTests
{
    private readonly UsesFragments f = new();

    [Theory]
    [InlineData("owned local", false, true)]
    [InlineData("owned field", false, true)]
    [InlineData("copyable field", false, true)]
    [InlineData("copyable field", true, false)]
    [InlineData("ordinary local", false, false)]
    public void ARefLocalIsJudgedAtTheLocationItWouldAlias(string shape, bool readonlyRef, bool refused)
    {
        var source = Location(shape);
        var alias = new LocalVariable("alias", source.Type) { IsRef = true, IsReadonly = readonlyRef };
        var declared = new LocalDeclarationStatement(alias, source);
        var view = new BodyView(new FlowGraphs(), _ => Holder.Owner, Holder.Borrowed, _ => null, Signatures.Empty, f.F.Clones());

        var calls = UsesTable.Of(new FlowStep(FlowStepKind.Declare, declared), view);

        Assert.Equal(refused ? [RowReason.OwnedLocationAliasedByRef] : [], UsesFragments.Refused(calls));
    }

    [Theory]
    [InlineData("owned field", true)]
    [InlineData("copyable field", true)]
    [InlineData("ordinary local", false)]
    public void ARefReturnIsJudgedAtTheLocationItWouldExpose(string shape, bool refused)
    {
        var source = Location(shape);
        var returned = new ReturnStatement(source, source.Type, isRef: true);
        var view = new BodyView(new FlowGraphs(), _ => Holder.Owner, Holder.Borrowed, _ => null, Signatures.Empty, f.F.Clones());

        var calls = UsesTable.Of(new FlowStep(FlowStepKind.Run, returned), view);

        Assert.Equal(refused ? [RowReason.OwnedLocationAliasedByRef] : [], UsesFragments.Refused(calls));
    }

    private Expression Location(string shape)
    {
        var owner = new ThisExpression(HandBuiltModel.Node(), f.Gauge);
        return shape switch
        {
            "owned local" => Ref(new LocalVariable("value", f.F.Engine)),
            "owned field" => Access(owner, f.Inner),
            "copyable field" => Access(owner, f.V),
            _ => Ref(new LocalVariable("value", HandBuiltModel.Class("Ordinary"))),
        };
    }
}