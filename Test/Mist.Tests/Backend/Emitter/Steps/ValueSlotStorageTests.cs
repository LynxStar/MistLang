using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.Backend.Emitter.Steps;

[Trait("Tier", "1")]
public sealed class ValueSlotStorageTests
{
    [Fact]
    public void AnOptionalRuntimeValueKeepsPresenceButStoresItsDomain()
    {
        var model = new HandBuiltModel();
        var number = model.Type("Int32");
        var length = new UnknownValueType(number);
        var values = new ValueClosings();

        Assert.Same(number, values.ValueType(length));
        Assert.Same(number, TypeClasses.Payload(values.ValueType(new UnionType([length, model.Type("Void")]))));
    }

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
    public void EqualClosingLayoutsShareAUnionPayloadWithoutLosingOtherMembers()
    {
        var model = new HandBuiltModel();
        var number = model.Type("Int32");
        var text = model.Type("String");
        var holder = Class("Holder");
        holder.TypeParametersList.Add(new TypeParameter("N", 0, new(null), holder) { IsDependent = true, Domain = number });
        var first = new ConstructedType(holder, [new LiftedType(number, 5L)]);
        var second = new ConstructedType(holder, [new LiftedType(number, 8L)]);

        var storage = Assert.IsType<UnionType>(new ValueClosings().Canonical(new UnionType([first, second, text])));

        Assert.Contains(text, storage.Constituents);
        var shared = Assert.Single(storage.Constituents.OfType<ConstructedType>());
        Assert.Same(holder, shared.Definition);
        _ = Assert.IsType<UnknownValueType>(Assert.Single(shared.TypeArguments));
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