using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.Backend.Staged.Steps;

[Trait("Tier", "1")]
public sealed class ExtensionStorageTests
{
    [Fact]
    public void ExtensionParameterHasNoInstanceFieldOnTheCarrier()
    {
        var carrier = Class("Extensions");
        var domain = new HandBuiltModel().Type("Int32");
        carrier.TypeParametersList.Add(new TypeParameter("N", 0, new(null), null) { IsDependent = true, Domain = domain });
        var closed = new ConstructedType(carrier, [new UnknownValueType(domain)]);

        Assert.Empty(ValueClosings.Fields(closed));
    }
}