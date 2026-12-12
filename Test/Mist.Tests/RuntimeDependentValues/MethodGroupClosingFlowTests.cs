using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.RuntimeDependentValues;

[Trait("Tier", "2")]
public sealed class MethodGroupClosingFlowTests
{
    [Theory]
    [InlineData(false, false, true)]
    [InlineData(false, false, false)]
    [InlineData(false, true, true)]
    [InlineData(false, true, false)]
    [InlineData(true, false, true)]
    [InlineData(true, false, false)]
    [InlineData(true, true, true)]
    [InlineData(true, true, false)]
    public void AStatedClosingMeetsTheSameCapturedValueInAFunctionSignature(bool isStruct, bool compareResult, bool sameValue)
    {
        var slots = new HandBuiltSlots();
        var range = slots.Refinements.Between(slots.Int, 11L, 29L, "Range");
        var n = new LocalVariable("n", range);
        var expected = slots.Capture(sameValue ? n : new LocalVariable("m", range));
        var stated = slots.Capture(n);
        var definition = HandBuiltSlots.Generic(
            isStruct ? HandBuiltModel.Struct("Ring<>") : HandBuiltModel.Class("Ring<>"), "N", slots.ZeroOrPositive);
        var writtenType = slots.Closed(definition, expected.Value);
        var closedType = slots.Closed(definition, stated.Value);

        var typeParameter = new TypeParameter("T", 0, new Scope(null), null);
        var method = new Method("Id", typeParameter, [new Parameter("value", typeParameter)], new MemberModifiers { IsStatic = true });
        method.TypeParametersList.Add(typeParameter);
        typeParameter.DeclaringMethod = method;
        var target = new FunctionType([compareResult ? closedType : writtenType], compareResult ? writtenType : closedType);
        var reference = new FunctionReferenceExpression(HandBuiltModel.Node(), null, method, target)
        {
            TypeArguments = [closedType],
            Captures = [stated],
            ClosedParameterTypes = [closedType],
            ClosedReturnType = closedType,
        };
        var declaration = HandBuiltSlots.Declare(new LocalVariable("identity", target), reference, expected);

        var findings = slots.Refinements.Built.Analyze(new RefinementAnalyzer(), HandBuiltModel.Block(declaration));

        if(sameValue)
        {
            Assert.Empty(findings);
        }
        else
        {
            var refused = Assert.Single(findings);
            Assert.Equal("MIST0626", refused.Number.Value);
            Assert.Contains(compareResult ? "'n' and 'm'" : "'m' and 'n'", refused.Message, StringComparison.Ordinal);
        }
    }
}