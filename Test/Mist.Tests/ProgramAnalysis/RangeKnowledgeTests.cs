using Mist.ProgramAnalysis.Facts;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltRefinements;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class RangeKnowledgeTests
{
    [Fact]
    public void FromEndKeepsTheEvaluatedMagnitudeWhenItsLocalAlreadyHoldsAnotherValue()
    {
        var integer = new ClassType("Int32", "Standard", null, null, null);
        var index = new ClassType("Index", "Standard", null, null, null);
        var values = new FactValues();
        var magnitude = Local(integer, "distance");
        var earlier = new Term(values.Create(integer, "earlier", magnitude.Node));
        var state = FactState.Empty with
        {
            Results = FactState.Empty.Results.SetItem(magnitude, earlier),
            Bindings = Bindings.Empty.Set(magnitude.Local, values.Create(integer, "later", magnitude.Node)),
        };
        var factory = new Method("FromEnd", index, [new Parameter("value", integer)], new MemberModifiers { IsIntrinsic = true, IsStatic = true })
        {
            DeclaringType = index,
        };
        var call = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), factory),
            [magnitude], index, factory, [integer]);

        var captured = RangeKnowledge.Index(state, call);

        Assert.NotNull(captured);
        Assert.True(captured.FromEnd);
        Assert.Same(earlier, captured.Snapshot);
    }
}