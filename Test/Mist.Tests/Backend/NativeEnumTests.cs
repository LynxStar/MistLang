using Mist.Backends.CSharpTranspiler;
using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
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
    [InlineData(false)]
    [InlineData(true)]
    public void StaticStorageReachesTheEnumOfAnAutoPropertyAtAnyDepth(bool inProperty)
    {
        var shapes = new GenericDefaultShapes();
        var inner = (StructType)shapes.Type("Inner", isStruct: true);
        _ = Auto(inner, "Mode", Code("Int32", 1));
        _ = GenericDefaultShapes.Slot(inner, "Text", shapes.String);
        _ = GenericDefaultShapes.Constructor(inner, shapes.Integer);
        var middle = around(inner, "Middle");
        var outer = around(middle, "Outer");

        var owner = HandBuiltModel.Class("Owner");
        var modifiers = new MemberModifiers { IsStatic = true };
        var first = new Field("First", shapes.Integer, OwnershipKind.Unrestricted, modifiers) { Initializer = HandBuiltModel.Literal(shapes.Integer, 1) };
        owner.FieldsList.Add(first);
        var storage = Auto(owner, "Storage", outer, isStatic: true);

        Assert.Contains("(ref \u01c0value) = Probe.Code.Value;", emitted(inner), StringComparison.Ordinal);
        Assert.Contains("Name = \"<Mode>k__BackingField\"", emitted(inner), StringComparison.Ordinal);
        Assert.Contains($" = {start(inner)};", emitted(middle), StringComparison.Ordinal);
        Assert.Contains($" = {start(middle)};", emitted(outer), StringComparison.Ordinal);
        Assert.NotNull(start(outer));
        Assert.Equal([storage, first], ClassStorageEmitter.InEmissionOrder(owner));

        StructType around(StructType held, string name)
        {
            var type = (StructType)shapes.Type(name, isStruct: true);
            _ = inProperty ? Auto(type, "In", held) : (object)GenericDefaultShapes.Slot(type, "In", held);
            _ = GenericDefaultShapes.Constructor(type, shapes.Integer);
            return type;
        }

        static string? start(StructType type)
        {
            return StructStamp.ForStaticStorage(type, new DiagnosticBag());
        }

        static string emitted(StructType type)
        {
            var writer = new CSharpWriter();
            StaticEnumFields.Emit(type, writer);
            return writer.ToString();
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void StaticStorageUsesTheClosedTypesOfGenericSlots(bool inProperty, bool nested)
    {
        var shapes = new GenericDefaultShapes();
        var slot = (StructType)shapes.Type("Slot", isStruct: true);
        var parameter = GenericDefaultShapes.Parameter(slot);
        if(inProperty)
        {
            _ = Auto(slot, "Value", parameter);
        }
        else
        {
            _ = GenericDefaultShapes.Slot(slot, "Value", parameter);
        }

        _ = GenericDefaultShapes.Slot(slot, "Text", shapes.String);
        _ = GenericDefaultShapes.Constructor(slot, parameter);

        var mode = Code("Int32", 1);
        var inner = GenericDefaultShapes.Construct(slot, mode);
        var closed = nested ? GenericDefaultShapes.Construct(slot, inner) : inner;
        var owner = HandBuiltModel.Class("Owner");
        var modifiers = new MemberModifiers { IsStatic = true };
        var first = new Field("First", shapes.Integer, OwnershipKind.Unrestricted, modifiers) { Initializer = HandBuiltModel.Literal(shapes.Integer, 1) };
        var field = new Field("Storage", closed, OwnershipKind.Unrestricted, modifiers);
        owner.FieldsList.AddRange([first, field]);
        var property = Auto(owner, "StorageProperty", closed, isStatic: true);
        var writer = new CSharpWriter();
        StaticEnumFields.Emit(slot, writer);

        var start = StructStamp.ForStaticStorage(closed, new DiagnosticBag());
        const string leaf = "Probe.Slot<Probe.Code>.ǀEnumStorage.ǀCreate(Probe.Code.Value)";
        Assert.Equal(nested ? $"Probe.Slot<Probe.Slot<Probe.Code>>.ǀEnumStorage.ǀCreate({leaf})" : leaf, start);
        Assert.Contains("ǀCreate(T ǀdefault0)", writer.ToString(), StringComparison.Ordinal);
        Assert.Contains(inProperty ? "ǀOfValue(ref ǀvalue) = ǀdefault0;" : "ǀvalue.Value = ǀdefault0;", writer.ToString(), StringComparison.Ordinal);
        Assert.Equal([field, property, first], ClassStorageEmitter.InEmissionOrder(owner));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AStructInsideKeepsTheEnumItsOwnDefaultStates(bool constructed)
    {
        var shapes = new GenericDefaultShapes();
        var mode = Code("Int32", 1);
        var other = new EnumMember("Other", false, HandBuiltModel.Literal(mode.UnderlyingType!, 2));
        mode.MembersList.Add(other);
        var inner = (StructType)shapes.Type("Inner", isStruct: true);
        var stated = new MemberAccessExpression(HandBuiltModel.Node(), new TypeReferenceExpression(HandBuiltModel.Node(), mode), "Other", mode, member: new EnumMemberResult(other, mode));
        _ = GenericDefaultShapes.Slot(inner, "Mode", mode, stated);
        if(constructed)
        {
            _ = GenericDefaultShapes.Constructor(inner, shapes.Integer);
        }

        var writer = new CSharpWriter();
        StaticEnumFields.Emit(inner, writer);

        Assert.Contains($"value.Mode = Probe.Code.{(constructed ? "Value" : "Other")};", writer.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("member", "Other")]
    [InlineData("default", "Value")]
    [InlineData("computed", null)]
    public void StaticStorageWritesOnlyTheNestedDefaultItCanName(string written, string? expected)
    {
        var shapes = new GenericDefaultShapes();
        var node = HandBuiltModel.Node();
        var mode = Code("Int32", 1);
        var other = new EnumMember("Other", false, HandBuiltModel.Literal(mode.UnderlyingType!, 2));
        mode.MembersList.Add(other);
        var member = new MemberAccessExpression(node, new TypeReferenceExpression(node, mode), "Other", mode, member: new EnumMemberResult(other, mode));
        Expression value = written switch
        {
            "member" => member,
            "default" => new DefaultExpression(node, mode),
            _ => new InvocationExpression(node, new TypeReferenceExpression(node, mode), [], mode, null, []),
        };
        var inner = (StructType)shapes.Type("Inner", isStruct: true);
        _ = GenericDefaultShapes.Slot(inner, "Mode", mode);
        _ = GenericDefaultShapes.Constructor(inner, mode);
        GenericDefaultShapes.Block(inner, new DefaultValueEntry("Mode", value));
        var outer = (StructType)shapes.Type("Outer", isStruct: true);
        _ = GenericDefaultShapes.Slot(outer, "In", inner);
        _ = GenericDefaultShapes.Slot(outer, "Text", shapes.String);
        _ = GenericDefaultShapes.Constructor(outer, mode);

        var writer = new CSharpWriter();
        StaticEnumFields.Emit(inner, writer);
        StaticEnumFields.Emit(outer, writer);

        if(expected is null)
        {
            Assert.Null(StructStamp.ForStaticStorage(outer, new DiagnosticBag()));
            Assert.Empty(writer.ToString());
            return;
        }

        Assert.NotNull(StructStamp.ForStaticStorage(outer, new DiagnosticBag()));
        Assert.Contains($"value.Mode = Probe.Code.{expected};", writer.ToString(), StringComparison.Ordinal);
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

    private static Property Auto(ConcreteType owner, string name, IMistType type, bool isStatic = false)
    {
        var property = new Property(name, type, new MemberModifiers { Accessibility = Accessibility.Public, IsStatic = isStatic })
        {
            DeclaringType = owner,
            Getter = new PropertyAccessor { IsAuto = true },
            Setter = new PropertyAccessor { IsAuto = true },
        };
        owner.PropertiesList.Add(property);
        return property;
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