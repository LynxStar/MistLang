// Tier 3 (Component): how a CLR nested generic type projects. The CLR repeats a declaring type's
// parameters on the nested type, so Bag`1+Enumerator carries a T that is Bag's, exactly as
// List`1+Enumerator does. Asserted on the projected signature and its substitution, over compiled metadata.

using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Backend;

[Trait("Tier", "3")]
public sealed class ClrNestedGenericProjectionTests(AmbientTypeProviderV2InteropFixture fixture)
    : IClassFixture<AmbientTypeProviderV2InteropFixture>
{
    [Fact]
    public void TheNestedDefinitionHasNoParametersOfItsOwn()
    {
        var enumerator = Assert.Single(Bag.NestedTypes, nested => nested.Name == "Enumerator");

        Assert.Empty(Assert.IsAssignableFrom<MemberType>(enumerator).TypeParametersList);
    }

    [Fact]
    public void AReturnedNestedTypeCarriesTheEnclosingInstantiationNotAnArgument()
    {
        var returned = Assert.IsType<ConstructedType>(GetEnumerator.ReturnType);

        Assert.Empty(returned.TypeArguments);
        Assert.Same(Bag, Assert.IsType<ConstructedType>(returned.Enclosing).Definition);
    }

    private ClassType Bag => fixture.Type("Bag<>");

    private Method GetEnumerator => Bag.MethodsList.Single(method => method.Name == "GetEnumerator" && method.ParametersList.Count == 0);
}