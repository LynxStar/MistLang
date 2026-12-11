using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class ClosedSlotReadTests
{
    private readonly TypeInterner interner = new();

    [Theory]
    [InlineData("Int64")]
    [InlineData("Byte")]
    [InlineData("UInt64")]
    public void ALiteralClosingAWiderOrNarrowerSlot_IsReadInTheSlotsPrimitive(string domain)
    {
        var primitive = Standard(domain);
        var closing = interner.LiftLiteral(Standard("Int32"), 5L);

        var read = Assert.IsType<LiftedType>(interner.ReadOf(Slot(primitive), closing));

        Assert.Same(primitive, read.Type);
        Assert.Same(interner.LiftLiteral(primitive, 5L), read);
    }

    [Fact]
    public void ALiteralClosingASlotOfItsOwnPrimitive_IsReadAsTheClosingItself()
    {
        var int32 = Standard("Int32");
        var closing = interner.LiftLiteral(int32, 5L);

        Assert.Same(closing, interner.ReadOf(Slot(int32), closing));
    }

    [Fact]
    public void ARefinedSlot_IsReadInThePrimitiveItRefines()
    {
        var int64 = Standard("Int64");
        var closing = interner.LiftLiteral(Standard("Int32"), 5L);

        var read = Assert.IsType<LiftedType>(interner.ReadOf(Slot(HandBuiltModel.Refined(int64, "Positive")), closing));

        Assert.Same(int64, read.Type);
    }

    [Fact]
    public void WhatIsNotALiteralClosingADependentSlot_IsReadAsWritten()
    {
        var int64 = Standard("Int64");
        var literal = interner.LiftLiteral(Standard("Int32"), 5L);
        var forwarded = Slot(int64);
        var ordinary = new TypeParameter("T", 0, new Scope(null), null);
        var pack = new TypeParameter("Ts", 0, new Scope(null), null) { IsDependent = true, Domain = int64, PackKind = TypePackKind.Unbracketed };
        var flag = interner.LiftLiteral(Standard("Boolean"), true);

        Assert.Same(forwarded, interner.ReadOf(Slot(int64), forwarded));
        Assert.Same(literal, interner.ReadOf(ordinary, literal));
        Assert.Same(literal, interner.ReadOf(pack, literal));
        Assert.Same(flag, interner.ReadOf(Slot(int64), flag));
    }

    private static StructType Standard(string name)
    {
        return new StructType(name, "Standard", new Scope(null), null, null);
    }

    private static TypeParameter Slot(IMistType domain)
    {
        return new TypeParameter("N", 0, new Scope(null), null) { IsDependent = true, Domain = (MistType)domain };
    }
}