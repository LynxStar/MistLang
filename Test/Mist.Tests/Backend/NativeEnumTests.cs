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
    [InlineData(true)]
    [InlineData(false)]
    public void StaticStructWithAConstructorKeepsTheEnumDefaultBesideAReference(bool text)
    {
        var shapes = new GenericDefaultShapes();
        var made = (StructType)shapes.Type("Made", isStruct: true);
        _ = GenericDefaultShapes.Slot(made, "Mode", Code("Int32", 1));
        _ = GenericDefaultShapes.Slot(made, "Other", text ? shapes.String : shapes.Type("Other"));
        _ = GenericDefaultShapes.Constructor(made, shapes.Integer);

        var owner = HandBuiltModel.Class("Owner");
        var modifiers = new MemberModifiers { IsStatic = true };
        var first = new Field("First", shapes.Integer, OwnershipKind.Unrestricted, modifiers) { Initializer = HandBuiltModel.Literal(shapes.Integer, 1) };
        var storage = new Field("Storage", made, OwnershipKind.Unrestricted, modifiers);
        owner.FieldsList.AddRange([first, storage]);

        var writer = new CSharpWriter();
        StaticEnumFields.Emit(made, writer);

        Assert.Contains("value.Mode = Probe.Code.Value;", writer.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("value.Other", writer.ToString(), StringComparison.Ordinal);
        Assert.NotNull(StructStamp.ForStaticStorage(made, new DiagnosticBag()));
        Assert.Equal([storage, first], ClassStorageEmitter.InEmissionOrder(owner));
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

    [Theory]
    [InlineData(0)]
    [InlineData(7)]
    public void AnotherEnumsDeclaredDefaultIsAConstant(int number)
    {
        var other = Code("Int32", number);
        other.MembersList.Insert(0, new EnumMember("First", false, HandBuiltModel.Literal(other.UnderlyingType!, 3)));
        var type = Holding(new DefaultExpression(HandBuiltModel.Node(), other), "Int64");

        Assert.True(NativeEnum.Holds(type));
        Assert.Equal(number, NativeEnum.Number(type, type.MembersList[0]));
    }

    [Fact]
    public void ADefaultCanCountFromItsOwnEnumsLaterDefault()
    {
        var type = Code("Int32", 4);
        var number = type.UnderlyingType!;
        var own = new CastExpression(HandBuiltModel.Node(), new DefaultExpression(HandBuiltModel.Node(), type), number, [], number);
        var next = new EnumMember("Next", false, new BinaryExpression(HandBuiltModel.Node(), own, BinaryOperatorKind.Add, HandBuiltModel.Literal(number, 1), number));
        type.MembersList.Insert(0, next);

        Assert.True(NativeEnum.Holds(type));
        Assert.Equal(5, NativeEnum.Number(type, next));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ADefaultWithNoConstantUsesTheStruct(bool circular)
    {
        var other = Code("Int32", 0);
        other.MembersList.Clear();
        var type = Holding(new DefaultExpression(HandBuiltModel.Node(), other), "Int32");
        Expression value = circular
            ? new DefaultExpression(HandBuiltModel.Node(), type)
            : new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("n", other.UnderlyingType!));
        other.MembersList.Add(new EnumMember("Value", true, value));

        Assert.False(NativeEnum.Holds(type));
    }

    [Fact]
    public void ACharacterBecomesItsNumberInTheBacking()
    {
        var character = new StructType("Char", "Standard", null, null, null);
        var type = Code("Int32", 1);
        var letter = new EnumMember("Letter", false, HandBuiltModel.Literal(character, 'a'));
        var next = new EnumMember("Next", false, new BinaryExpression(HandBuiltModel.Node(), HandBuiltModel.Literal(character, 'a'), BinaryOperatorKind.Add, HandBuiltModel.Literal(type.UnderlyingType!, 1), type.UnderlyingType!));
        type.MembersList.AddRange([letter, next]);

        Assert.True(NativeEnum.Holds(type));
        Assert.Equal('a', NativeEnum.Number(type, letter));
        Assert.Equal('b', NativeEnum.Number(type, next));
    }

    [Theory]
    [InlineData("backing", "a C# enum cannot be backed by 'string'")]
    [InlineData("computed", "the value of its member 'Other' is not a C# constant")]
    [InlineData("duplicate", "its members 'Value' and 'Other' have the same number, which a C# enum cannot tell apart")]
    [InlineData("reserved", "C# reserves the enum member name 'value__'")]
    [InlineData("none", null)]
    [InlineData("unbound", null)]
    public void AnObstacleIsNamedOnceEveryValueIsBound(string shape, string? expected)
    {
        var type = Code("Int32", 1);
        var number = type.UnderlyingType!;
        type.UnderlyingType = shape == "backing" ? new StructType("String", "Standard", null, null, null) : number;
        type.MembersList.Add(new EnumMember(shape == "reserved" ? "value__" : "Other", false, shape switch
        {
            "computed" => new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("n", number)),
            "duplicate" => HandBuiltModel.Literal(number, 1),
            "unbound" => null,
            _ => HandBuiltModel.Literal(number, 2),
        }));

        Assert.Equal(expected, NativeEnum.WhyNot(type));
    }

    [Fact]
    public void AskingBeforeTheValuesBindDoesNotSettleTheRepresentation()
    {
        var type = Code("Int32", 1);
        var next = new EnumMember("Next", false, null);
        type.MembersList.Add(next);
        Assert.Null(NativeEnum.WhyNot(type));

        next.Value = HandBuiltModel.Literal(type.UnderlyingType!, 1);
        Assert.NotNull(NativeEnum.WhyNot(type));

        next.Value = HandBuiltModel.Literal(type.UnderlyingType!, 2);
        Assert.Null(NativeEnum.WhyNot(type));
        Assert.True(NativeEnum.Holds(type));
    }

    private static EnumType Holding(Expression value, string backing)
    {
        var type = Code(backing, 0);
        type.MembersList.Clear();
        var number = type.UnderlyingType!;
        type.MembersList.Add(new EnumMember("Held", true, new CastExpression(HandBuiltModel.Node(), value, number, [], number)));
        return type;
    }

    private static EnumType Code(string backing, int number)
    {
        var underlying = new StructType(backing, "Standard", null, null, null) { Modifiers = new MemberModifiers { IsIntrinsic = true } };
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