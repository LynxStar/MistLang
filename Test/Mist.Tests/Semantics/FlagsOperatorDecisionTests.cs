using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class FlagsOperatorDecisionTests
{
    private readonly HandBuiltModel built = new();

    [Theory]
    [InlineData((int)BinaryOperatorKind.BitwiseOr)]
    [InlineData((int)BinaryOperatorKind.BitwiseAnd)]
    [InlineData((int)BinaryOperatorKind.ExclusiveOr)]
    public void BitwiseOperatorsPreserveOneFlagsType(int operation)
    {
        var kind = (BinaryOperatorKind)operation;
        var flags = Flags("Access");
        var other = Flags("Other");

        Assert.Same(flags, OperatorAdmissibility.Binary(kind, flags, flags, type => built.Type(type.Name)).Type);
        Assert.Null(OperatorAdmissibility.Binary(kind, flags, other, type => built.Type(type.Name)).Type);
        Assert.Null(OperatorAdmissibility.Binary(kind, flags, built.Type("Int32"), type => built.Type(type.Name)).Type);
    }

    [Fact]
    public void ComplementPreservesTheFlagsTypeAndAnOrdinaryEnumIsRefused()
    {
        var flags = Flags("Access");
        var ordinary = HandBuiltModel.Enum("Mode", built.Type("Byte"));

        Assert.Same(flags, OperatorAdmissibility.Unary(UnaryOperatorKind.BitwiseNot, flags).Type);
        Assert.Null(OperatorAdmissibility.Unary(UnaryOperatorKind.BitwiseNot, ordinary).Type);
        Assert.Null(OperatorAdmissibility.Binary(BinaryOperatorKind.BitwiseOr, ordinary, ordinary, type => built.Type(type.Name)).Type);
    }

    [Fact]
    public void PackedEnumsDoNotAcquireArithmeticOrNumericEquality()
    {
        var flags = Flags("Access");
        flags.Packing = new PackedRegion(HandBuiltModel.Node(), true, null, null);
        var number = built.Type("Int32");

        Assert.Null(OperatorAdmissibility.Binary(BinaryOperatorKind.Add, flags, number, type => built.Type(type.Name)).Type);
        Assert.Null(OperatorAdmissibility.Binary(BinaryOperatorKind.LessThan, flags, flags, type => built.Type(type.Name)).Type);
        Assert.Null(OperatorAdmissibility.Binary(BinaryOperatorKind.Equal, flags, number, type => built.Type(type.Name)).Type);
        Assert.Null(OperatorAdmissibility.Binary(BinaryOperatorKind.LeftShift, flags, number, type => built.Type(type.Name)).Type);
    }

    [Theory]
    [InlineData((int)BinaryOperatorKind.Add, (int)OperatorKind.Plus)]
    [InlineData((int)BinaryOperatorKind.Equal, (int)OperatorKind.EqualEqual)]
    public void NumericOverloadsCannotBypassThePackedEnumRule(int binary, int declared)
    {
        var number = built.Type("Int32");
        number.OperatorsList.Add(new Operator((OperatorKind)declared, number,
            [new Parameter("left", number), new Parameter("right", number)], new MemberModifiers { IsStatic = true, IsIntrinsic = true })
        { DeclaringType = number });
        var flags = Flags("Access");
        flags.Packing = new PackedRegion(HandBuiltModel.Node(), true, null, null);
        flags.HasFlagBacking = true;
        flags.UnderlyingType = number;

        Assert.NotNull(OperatorSelection.Select((OperatorKind)declared, [flags, number], null, built.Interner).Selected);
        Assert.Null(OperatorAdmissibility.Binary((BinaryOperatorKind)binary, flags, number, type => built.Type(type.Name), interner: built.Interner).Type);
    }

    private EnumType Flags(string name)
    {
        var flags = HandBuiltModel.Enum(name, built.Type("Byte"));
        flags.IsFlags = true;
        return flags;
    }
}