using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Model.Enums;

namespace Mist.Tests.Construction;

[Trait("Tier", "1")]
public sealed class OperatorParameterCountTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    public void LogicalNotArityErrorExpectsOneParameter(int count)
    {
        var arguments = OperatorBuilder.GetParameterCountErrorArguments(OperatorKind.Exclamation, count);

        Assert.NotNull(arguments);
        Assert.Collection(arguments,
            expected =>
            {
                var sequence = Assert.IsType<SequenceValue>(expected);
                Assert.Equal(SlotKind.Quantity, sequence.ElementKind);
                Assert.Equal(new QuantityValue(1), Assert.Single(sequence.Items));
            },
            actual => Assert.Equal(new QuantityValue(count), actual));
    }
}