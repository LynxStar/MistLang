using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class PropertyBackingStorageEmissionTests
{
    private static readonly MemberModifiers Public = new() { Accessibility = Accessibility.Public };

    private readonly ClassType integer = new("Int32", "Standard", new Scope(null), null, null)
    {
        Modifiers = Public with { IsIntrinsic = true },
    };

    [Fact]
    public void AutoGetterBesideABodiedSetter_ReadsTheDeclaredBackingField()
    {
        var property = Declare(HandBuiltModel.Class("Holder"), autoGetter: true, bodiedSetter: true);

        Assert.Equal(
            "private int __Count_field;\npublic int Count\n{\n    get => __Count_field;\n    set => __Count_field = 7;\n}\n",
            Emit(property));
    }

    [Fact]
    public void BodiedGetterBesideAnAutoSetter_WritesTheDeclaredBackingField()
    {
        var property = Declare(HandBuiltModel.Class("Holder"), autoGetter: false, bodiedSetter: false);

        Assert.Equal(
            "private int __Count_field;\npublic int Count\n{\n    get => __Count_field;\n    set => __Count_field = value;\n}\n",
            Emit(property));
    }

    [Fact]
    public void Initializer_IsCarriedByTheDeclaredBackingField()
    {
        var property = Declare(HandBuiltModel.Class("Holder"), autoGetter: true, bodiedSetter: true);
        property.Initializer = HandBuiltModel.Literal(integer, 5L);

        var text = Emit(property);

        Assert.StartsWith("private int __Count_field = 5;\n", text, StringComparison.Ordinal);
        Assert.EndsWith("}\n", text, StringComparison.Ordinal);
    }

    [Fact]
    public void StaticProperty_DeclaresAStaticBackingField()
    {
        var property = Declare(HandBuiltModel.Class("Holder"), autoGetter: true, bodiedSetter: true, isStatic: true);

        Assert.StartsWith("private static int __Count_field;\n", Emit(property), StringComparison.Ordinal);
    }

    [Fact]
    public void PropertyOfAReadonlyType_DeclaresAReadonlyBackingField()
    {
        var holder = HandBuiltModel.Struct("Holder");
        holder.Modifiers = Public with { IsReadonly = true };
        var property = Declare(holder, autoGetter: false, bodiedSetter: false);

        Assert.StartsWith("private readonly int __Count_field;\n", Emit(property), StringComparison.Ordinal);
    }

    [Fact]
    public void PropertyAWritableStructAbsorbedFromAReadonlyOne_DeclaresAWritableBackingField()
    {
        var holder = HandBuiltModel.Struct("Holder");
        holder.Modifiers = Public with { IsReadonly = true };
        var property = Declare(holder, autoGetter: false, bodiedSetter: false);

        Assert.StartsWith("private int __Count_field;\n", Emit(property, HandBuiltModel.Struct("Wider")), StringComparison.Ordinal);
    }

    [Fact]
    public void NarrowedSetter_KeepsItsAccessibilityOverTheDeclaredBackingField()
    {
        var property = Declare(HandBuiltModel.Class("Holder"), autoGetter: true, bodiedSetter: true, setterAccess: Accessibility.Private);

        Assert.Contains("\n    private set => __Count_field = 7;\n", Emit(property), StringComparison.Ordinal);
    }

    [Fact]
    public void AutoProperty_KeepsTheStorageCSharpSynthesizes()
    {
        var property = Declare(HandBuiltModel.Class("Holder"), autoGetter: true, bodiedSetter: false);

        Assert.Equal("public int Count { get; set; }\n", Emit(property));
    }

    [Theory]
    [InlineData(false, false, "private int __Sink_field;\npublic int Sink\n{\n    set => __Sink_field = value;\n}\n")]
    [InlineData(true, false, "private static int __Sink_field;\npublic static int Sink\n{\n    set => __Sink_field = value;\n}\n")]
    [InlineData(false, true, "private int __Sink_field;\npublic int Sink\n{\n    init => __Sink_field = value;\n}\n")]
    public void SetOnlyAutoProperty_WritesADeclaredBackingField(bool isStatic, bool isInit, string expected)
    {
        var property = SetOnly(HandBuiltModel.Class("Holder"), isStatic, isInit);

        Assert.Equal(expected, Emit(property));
        Assert.Equal("__Sink_field", BackingStorage.MetadataName(property));
    }

    [Fact]
    public void SetOnlySlotOfAnAbstract_DeclaresNoBackingField()
    {
        Assert.Null(BackingStorage.DeclaredField(SetOnly(new AbstractType("Sinks", "Probe", new Scope(null), null, null), isStatic: false, isInit: false)));
    }

    [Theory]
    [InlineData(Accessibility.Public, Accessibility.Private, Accessibility.Public, "public int Count { private get; set; }\n")]
    [InlineData(Accessibility.Public, Accessibility.Public, Accessibility.Protected, "public int Count { get; protected set; }\n")]
    [InlineData(Accessibility.Public, Accessibility.Public, Accessibility.Internal, "public int Count { get; internal set; }\n")]
    [InlineData(Accessibility.Protected, Accessibility.Private, Accessibility.Public, "protected int Count { private get; set; }\n")]
    [InlineData(Accessibility.Public, Accessibility.Private, Accessibility.Private, "private int Count { get; set; }\n")]
    [InlineData(Accessibility.Public, Accessibility.Internal, Accessibility.Private, "internal int Count { get; private set; }\n")]
    [InlineData(Accessibility.Public, Accessibility.Protected, Accessibility.Internal, "protected internal int Count { get; internal set; }\n")]
    public void NarrowedAccessors_SpellAtMostOneModifierBesideTheMembers(
        Accessibility declared, Accessibility getter, Accessibility setter, string expected)
    {
        Assert.Equal(expected, Emit(Narrowed(HandBuiltModel.Class("Holder"), declared, getter, setter)));
    }

    [Fact]
    public void ProtectedAccessorOfAStruct_IsSpelledInternal()
    {
        Assert.Equal("public int Count { get; internal set; }\n",
            Emit(Narrowed(HandBuiltModel.Struct("Pair"), Accessibility.Public, Accessibility.Public, Accessibility.Protected)));
    }

    [Fact]
    public void ProtectedGetterAStructInherits_IsSpelledInternal()
    {
        var declared = new Property("Count", integer, Public)
        {
            Getter = new PropertyAccessor { IsAuto = true, Accessibility = Accessibility.Protected },
            Setter = new PropertyAccessor { IsAuto = true, IsInit = true },
            DeclaringType = HandBuiltModel.Struct("Root"),
        };

        Assert.Equal("internal int Count { get; set; }\n", Emit(StructFlattener.Inheritable(declared, HandBuiltModel.Struct("Leaf")), HandBuiltModel.Struct("Leaf")));
    }

    [Fact]
    public void NarrowedAccessorWithoutAPartner_GivesTheMemberItsAccess()
    {
        var property = SetOnly(HandBuiltModel.Class("Holder"), isStatic: false, isInit: false, Accessibility.Private);

        Assert.Contains("\nprivate int Sink\n{\n    set => ", Emit(property), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, false, "public int __Count_Holder0 { get; set; }\n")]
    [InlineData(true, true, "private int ____Count_Holder0_field;\npublic int __Count_Holder0\n{\n    get => ____Count_Holder0_field;\n")]
    public void AQualifiedProperty_KeepsItsStorageUnderItsHiddenName(bool autoGetter, bool bodiedSetter, string expected)
    {
        var counted = new AbstractType("ICounted", "Probe", new Scope(null), null, null) { Modifiers = Public };
        counted.PropertiesList.Add(new Property("Count", integer, Public) { DeclaringType = counted, Getter = new PropertyAccessor(), Setter = new PropertyAccessor() });
        var holder = HandBuiltModel.Class("Holder");
        holder.BaseAbstractTypes.Add(counted);
        var qualified = Declare(holder, autoGetter, bodiedSetter, closing: counted);
        var plain = Declare(holder, autoGetter, bodiedSetter);

        Assert.StartsWith(expected, Emit(qualified), StringComparison.Ordinal);
        Assert.NotEqual(BackingStorage.Slot(plain), BackingStorage.Slot(qualified));
        Assert.NotEqual(BackingStorage.MetadataName(plain), BackingStorage.MetadataName(qualified));
        Assert.Contains(BackingStorage.MemberName(qualified), BackingStorage.MetadataName(qualified), StringComparison.Ordinal);
    }

    private Property SetOnly(MemberType owner, bool isStatic, bool isInit, Accessibility access = Accessibility.Public)
    {
        return new Property("Sink", integer, Public with { IsStatic = isStatic })
        {
            Setter = new PropertyAccessor { IsAuto = true, IsInit = isInit, Accessibility = access },
            DeclaringType = owner,
        };
    }

    private Property Narrowed(MemberType owner, Accessibility declared, Accessibility getter, Accessibility setter)
    {
        return new Property("Count", integer, new MemberModifiers { Accessibility = declared })
        {
            Getter = new PropertyAccessor { IsAuto = true, Accessibility = getter },
            Setter = new PropertyAccessor { IsAuto = true, Accessibility = setter },
            DeclaringType = owner,
        };
    }

    private Property Declare(
        ConcreteType owner, bool autoGetter, bool bodiedSetter, bool isStatic = false, Accessibility setterAccess = Accessibility.Public,
        AbstractType? closing = null)
    {
        var property = new Property("Count", integer, Public with { IsStatic = isStatic, Accessibility = closing is null ? Accessibility.Public : Accessibility.Private })
        {
            ImplementedClosing = closing,
            Getter = new PropertyAccessor { IsAuto = autoGetter },
            Setter = new PropertyAccessor { IsAuto = !bodiedSetter, Accessibility = setterAccess },
            DeclaringType = owner,
        };
        var node = HandBuiltModel.Node();

        if(!autoGetter)
        {
            property.Getter!.ExpressionBody = new BackingFieldReferenceExpression(node, property);
        }

        if(bodiedSetter)
        {
            property.Setter!.ExpressionBody = new AssignmentExpression(
                node, new BackingFieldReferenceExpression(node, property), HandBuiltModel.Literal(integer, 7L), integer);
        }

        property.UsesBackingField = !autoGetter || bodiedSetter;
        owner.PropertiesList.Add(property);
        return property;
    }

    private static string Emit(Property property, StructType? self = null)
    {
        var writer = new CSharpWriter();
        var bag = new DiagnosticBag();

        PropertyEmitter.Emit(property, emitReadonly: false, readonlyGetter: false, writer, bag, self: self);

        Assert.Empty(bag.ToImmutableArray());
        return writer.ToString().Replace("\r\n", "\n", StringComparison.Ordinal);
    }
}