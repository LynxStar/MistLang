using Mist.ProgramAnalysis.Facts;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.ProgramAnalysis.Facts;

[Trait("Tier", "1")]
public sealed class DependentIntegralRangeTests
{
    [Theory]
    [InlineData("SByte", -128, 127)]
    [InlineData("Byte", 0, 255)]
    [InlineData("Char", 0, 65535)]
    public void OpenDependentParameterUsesItsAnnotatedDomainsRange(string domain, int low, int high)
    {
        Assert.Equal(new IntegralInterval(low, high), IntegralTypes.Range(Dependent(domain)));
    }

    [Fact]
    public void BooleanDependentParameterHasNoIntegralRange()
    {
        Assert.Null(IntegralTypes.Range(Dependent("Boolean")));
    }

    private static TypeParameter Dependent(string domain)
    {
        return new TypeParameter("N", 0, new Scope(null), null)
        {
            IsDependent = true,
            Domain = new StructType(domain, "Standard", null, null, null),
        };
    }
}