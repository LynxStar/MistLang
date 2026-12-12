using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Model.Types;
using static Mist.Tests.Backend.SizedSequenceTypes;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class TaggedOptionalTests
{
    [Fact]
    public void AUnionWithSeveralPresentArmsChecksTheVoidTag()
    {
        var twoArms = new UnionType([IntegerType, StringType, VoidType]);
        var threeArms = new UnionType([BooleanType, IntegerType, StringType, VoidType]);

        Assert.Equal("local.IsVoid", TaggedOptional.AbsenceTest(twoArms, "local"));
        Assert.Equal("slots[index].IsVoid", TaggedOptional.AbsenceTest(threeArms, "slots[index]"));
    }

    [Fact]
    public void AUnionWithOnePresentArmChecksForNull()
    {
        Assert.Equal("number is null", TaggedOptional.AbsenceTest(OptionalOf(IntegerType), "number"));
        Assert.Equal("text is null", TaggedOptional.AbsenceTest(OptionalOf(StringType), "text"));
    }
}