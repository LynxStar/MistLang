using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class DependentNarrowWitnessReadTests
{
    [Theory]
    [InlineData("Int16", "((short)TN.Value)")]
    [InlineData("UInt16", "((ushort)TN.Value)")]
    [InlineData("SByte", "((sbyte)TN.Value)")]
    [InlineData("UInt32", "((uint)TN.Value)")]
    public void ValueRead_ConvertsTheWitnessToTheDeclaredIntegralDomain(string domainName, string expected)
    {
        var domain = new StructType(domainName, "Standard", new Scope(null), null, null);
        var parameter = new TypeParameter("N", 0, new Scope(null), null) { IsDependent = true, Domain = domain };

        Assert.Equal(expected, DependentCarrierNames.ValueRead(parameter));
    }
}