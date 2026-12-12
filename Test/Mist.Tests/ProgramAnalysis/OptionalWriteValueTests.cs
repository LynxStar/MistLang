using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model.Expressions;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class OptionalWriteValueTests
{
    [Fact]
    public void AnAbsenceLiteralMayBeVoidEvenWhenItsTypeIsTheOptionalStorageType()
    {
        var built = new HandBuiltModel();
        var number = built.Type("Int32");
        var optional = built.Interner.GetOrCreateUnionType([number, built.Type("Void")]);

        Assert.True(FactFlow.MayBeVoid(new VoidLiteralExpression(HandBuiltModel.Node(), VoidReading.Absence, optional)));
        Assert.True(FactFlow.MayBeVoid(HandBuiltRefinements.Local(optional)));
        Assert.False(FactFlow.MayBeVoid(HandBuiltModel.Literal(number, 7L)));
    }
}