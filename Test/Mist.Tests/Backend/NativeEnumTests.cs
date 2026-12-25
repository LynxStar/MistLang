using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class NativeEnumTests
{
    [Theory]
    [InlineData("Byte", "byte")]
    [InlineData("SByte", "sbyte")]
    [InlineData("Int16", "short")]
    [InlineData("UInt16", "ushort")]
    [InlineData("Int32", "int")]
    [InlineData("UInt32", "uint")]
    [InlineData("Int64", "long")]
    [InlineData("UInt64", "ulong")]
    public void AConstantKeepsItsNumberAndWidth(string backing, string spelling)
    {
        var type = Code(backing, 42);
        var writer = new CSharpWriter();
        EnumEmitter.Emit(type, writer, new DiagnosticBag());

        Assert.Contains($"internal enum Code : {spelling}", writer.ToString(), StringComparison.Ordinal);
        Assert.Contains("Value = 42,", writer.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(200, false)]
    public void OnlyAZeroDefaultSkipsTheFill(int number, bool zero)
    {
        var type = Code("Int32", number);

        Assert.Equal(zero, DeclaredZero.Holds(type));
        Assert.Equal("Probe.Code.Value", DefaultSynthesis.Expression(type));
    }

    [Theory]
    [InlineData("computed")]
    [InlineData("duplicate")]
    [InlineData("reserved")]
    public void AValueThatCannotKeepItsNameAndNumberUsesTheStruct(string reason)
    {
        var type = Code("Int32", 1);
        var number = type.UnderlyingType!;
        var one = HandBuiltModel.Literal(number, 1);
        Expression value = reason switch
        {
            "computed" => new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("n", number)),
            "duplicate" => new BinaryExpression(HandBuiltModel.Node(), one, BinaryOperatorKind.Add, HandBuiltModel.Literal(number, 0), number),
            _ => HandBuiltModel.Literal(number, 2),
        };
        type.MembersList.Add(new EnumMember(reason == "reserved" ? "value__" : "Other", false, value));

        Assert.False(NativeEnum.Holds(type));
        Assert.True(DeclaredZero.Holds(type));
    }

    private static EnumType Code(string backing, int number)
    {
        var underlying = new StructType(backing, "Standard", null, null, null);
        var type = new EnumType("Code", "Probe", null, null, null)
        {
            Assembly = new MistAssembly("Probe", MistAssemblyKind.Self),
            UnderlyingType = underlying,
            Modifiers = new MemberModifiers { Accessibility = Accessibility.Internal },
        };
        type.MembersList.Add(new EnumMember("Value", true, HandBuiltModel.Literal(underlying, number)));
        return type;
    }
}