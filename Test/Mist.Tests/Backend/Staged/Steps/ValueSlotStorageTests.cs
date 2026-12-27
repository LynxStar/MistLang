using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.Backend.Staged.Steps;

[Trait("Tier", "1")]
public sealed class ValueSlotStorageTests
{
    [Fact]
    public void ForwardedUnknownUsesTheReceivingClassDomain()
    {
        var model = new HandBuiltModel();
        var wide = model.Type("Int64");
        var cell = Class("Cell");
        cell.TypeParametersList.Add(new TypeParameter("N", 0, new(null), cell) { IsDependent = true, Domain = wide });
        var closed = new ConstructedType(cell, [new UnknownValueType(model.Type("Int32"))]);

        var owner = Assert.IsType<ConstructedType>(new ValueClosings().Canonical(closed));

        Assert.Same(wide, Assert.IsType<UnknownValueType>(Assert.Single(owner.TypeArguments)).Domain);
    }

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