using Mist.ProgramModel;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class FlagSetTests
{
    private readonly HandBuiltModel model = new();

    [Fact]
    public void FlagMembers_RunFromTheLowestFlagWhateverOrderDeclaresThem()
    {
        Assert.Equal(["Low", "Middle", "High"], FlagMembers("Int32", ("High", 16), ("Low", 1), ("Middle", 4)));
    }

    [Fact]
    public void AFlagWithSeveralNames_IsGivenOnceByItsFirstName()
    {
        Assert.Equal(["Read", "Write"], FlagMembers("Int32", ("Read", 1), ("View", 1), ("Write", 2), ("Store", 2)));
    }

    [Fact]
    public void AMemberWithNoFlagOrSeveral_IsNotAFlagMember()
    {
        Assert.Equal(["Read"], FlagMembers("Int32", ("None", 0), ("Read", 1), ("Mask", 13), ("All", -1)));
    }

    [Theory]
    [InlineData("SByte", (sbyte)1, sbyte.MinValue, (sbyte)-1)]
    [InlineData("Int16", (short)1, short.MinValue, (short)-1)]
    [InlineData("Int32", 1, int.MinValue, -1)]
    [InlineData("Int64", 1L, long.MinValue, -1L)]
    [InlineData("Byte", (byte)1, (byte)0x80, byte.MaxValue)]
    [InlineData("UInt16", (ushort)1, (ushort)0x8000, ushort.MaxValue)]
    [InlineData("UInt32", 1U, 0x80000000U, uint.MaxValue)]
    [InlineData("UInt64", 1UL, 0x8000000000000000UL, ulong.MaxValue)]
    public void TheTopFlagOfEachBase_IsOneFlagAndTheHighest(string underlying, object low, object top, object every)
    {
        Assert.Equal(["Low", "Top"], FlagMembers(underlying, ("Every", every), ("Top", top), ("Low", low)));
    }

    [Theory]
    [InlineData("Int32", 0, true)]
    [InlineData("Int32", 1, false)]
    [InlineData("Int32", 3, false)]
    [InlineData("SByte", sbyte.MinValue, false)]
    [InlineData("UInt64", 0UL, true)]
    [InlineData("UInt64", 0x8000000000000000UL, false)]
    public void OnlyAMemberHoldingZero_HasNoFlag(string underlying, object value, bool expected)
    {
        Assert.Equal(expected, FlagSet.HasNoFlag(Member(underlying, "Probed", value)));
    }

    private IEnumerable<string> FlagMembers(string underlying, params (string Name, object Value)[] members)
    {
        var type = HandBuiltModel.Enum("Probed", model.Type(underlying));
        type.MembersList.AddRange(members.Select(member => Member(underlying, member.Name, member.Value)));

        return FlagSet.FlagMembers(type).Select(member => member.Name);
    }

    private EnumMember Member(string underlying, string name, object value)
    {
        return new EnumMember(name, isDefault: false, HandBuiltModel.Literal(model.Type(underlying), value));
    }
}