using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.Generated;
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
public sealed class StorageDefaultEmissionTests
{
    private static readonly MemberModifiers Public = new() { Accessibility = Accessibility.Public };

    private readonly ClassType integer = new("Int32", "Standard", new Scope(null), null, null)
    {
        Modifiers = Public with { IsIntrinsic = true },
    };

    [Fact]
    public void AutoPropertyOfADefaultableClass_IsAssignedThatClassesDefault()
    {
        var holder = HandBuiltModel.Class("Holder");
        holder.PropertiesList.Add(AutoProperty("Defaulted", Inner()));

        Assert.Contains("this.Defaulted = Inner.__CreateDefault();", Emit(holder), StringComparison.Ordinal);
    }

    [Fact]
    public void AutoPropertyWithAnInitializer_IsLeftToIt()
    {
        var holder = HandBuiltModel.Class("Holder");
        var count = AutoProperty("Count", integer);
        count.Initializer = HandBuiltModel.Literal(integer, 5L);
        holder.PropertiesList.Add(count);

        Assert.DoesNotContain("this.Count", Emit(holder), StringComparison.Ordinal);
    }

    [Fact]
    public void GetOnlyAutoProperty_IsAssignedInTheSentinel()
    {
        var holder = HandBuiltModel.Class("Holder");
        holder.Modifiers = Public with { IsSealed = true };
        holder.PropertiesList.Add(AutoProperty("Defaulted", Inner(), getOnly: true));
        holder.ConstructorsList.Add(new Constructor("Holder", holder, [new Parameter("seed", integer)], Public) { DeclaringType = holder });
        holder.DefaultBlock = new DefaultBlock([], new DefaultBlockDeclarationNode());

        Assert.Contains(
            "private Holder(Mist.Emission.CSharp.__DefaultInit marker)\n{\n    this.Defaulted = Inner.__CreateDefault();\n}",
            Emit(holder), StringComparison.Ordinal);
    }

    [Fact]
    public void StaticAutoProperty_IsNotAssigned()
    {
        var holder = HandBuiltModel.Class("Holder");
        holder.PropertiesList.Add(AutoProperty("Shared", Inner(), isStatic: true));

        Assert.DoesNotContain("Shared", Emit(holder), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RefinementSlot_StartsFromItsBasesZero(bool property)
    {
        var holder = HandBuiltModel.Class("Factory");
        var refined = HandBuiltModel.Refined(integer, "NonNegativeInt");

        if(property)
        {
            holder.PropertiesList.Add(AutoProperty("Held", refined));
        }
        else
        {
            holder.FieldsList.Add(new Field("Held", refined, OwnershipKind.Unrestricted, Public));
        }

        Assert.Contains("this.Held = default(int);", Emit(holder), StringComparison.Ordinal);
    }

    [Fact]
    public void AncestorPropertyADerivedStructRedeclares_IsLeftToTheRedeclaration()
    {
        var meter = HandBuiltModel.Struct("Meter");
        meter.PropertiesList.Add(AutoProperty("Reading", integer));
        meter.PropertiesList.Add(AutoProperty("Scale", integer));
        var gauge = HandBuiltModel.Struct("Gauge");
        gauge.BaseType = meter;
        var reading = AutoProperty("Reading", integer);
        reading.Initializer = HandBuiltModel.Literal(integer, 9L);
        gauge.PropertiesList.Add(reading);

        var emitted = Emit(gauge);

        Assert.DoesNotContain("this.Reading", emitted, StringComparison.Ordinal);
        Assert.Contains("this.Scale = default(int);", emitted, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AQualifiedAutoProperty_IsZeroedUnderItsHiddenNameBesideAnInitializedPlainOne(bool isStruct)
    {
        ConcreteType holder = isStruct ? HandBuiltModel.Struct("Holder") : HandBuiltModel.Class("Holder");
        var plain = AutoProperty("Held", integer);
        plain.Initializer = HandBuiltModel.Literal(integer, 5L);
        holder.PropertiesList.Add(plain);
        holder.PropertiesList.Add(Qualified(holder, "Held"));

        var emitted = Emit(holder);

        Assert.Contains("this.__Held_Holder0 = default(int);", emitted, StringComparison.Ordinal);
        Assert.DoesNotContain("this.Held", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void AnAncestorsQualifiedProperty_IsAssignedBesideADerivedStructsPlainOne()
    {
        var meter = HandBuiltModel.Struct("Meter");
        meter.PropertiesList.Add(Qualified(meter, "Reading"));
        var gauge = HandBuiltModel.Struct("Gauge");
        gauge.BaseType = meter;
        gauge.PropertiesList.Add(AutoProperty("Reading", integer));

        var emitted = Emit(gauge);

        Assert.Contains("this.__Reading_Meter0 = default(int);", emitted, StringComparison.Ordinal);
        Assert.Contains("this.Reading = default(int);", emitted, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PropertyWithAnAccessorOfItsOwn_IsAssignedThroughItsDeclaredBackingField(bool isStruct)
    {
        ConcreteType holder = isStruct ? HandBuiltModel.Struct("Holder") : HandBuiltModel.Class("Holder");
        holder.PropertiesList.Add(CustomSetter("Count", integer));
        holder.PropertiesList.Add(CustomSetter("Defaulted", Inner(), autoGetter: true));

        var emitted = Emit(holder);

        Assert.Contains("this.__Count_field = default(int);", emitted, StringComparison.Ordinal);
        Assert.Contains("this.__Defaulted_field = Inner.__CreateDefault();", emitted, StringComparison.Ordinal);
        Assert.DoesNotContain("this.Count", emitted, StringComparison.Ordinal);
        Assert.DoesNotContain("this.Defaulted", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void PropertyWithAnAccessorOfItsOwnAndAnInitializer_IsLeftToItsBackingField()
    {
        var holder = HandBuiltModel.Class("Holder");
        var count = CustomSetter("Count", integer);
        count.Initializer = HandBuiltModel.Literal(integer, 5L);
        holder.PropertiesList.Add(count);

        Assert.DoesNotContain("Count", Emit(holder), StringComparison.Ordinal);
    }

    private static Property CustomSetter(string name, IMistType type, bool autoGetter = false)
    {
        var property = new Property(name, type, Public)
        {
            Getter = new PropertyAccessor { IsAuto = autoGetter },
            Setter = new PropertyAccessor(),
        };
        var node = HandBuiltModel.Node();
        property.Setter!.ExpressionBody = new AssignmentExpression(node, new BackingFieldReferenceExpression(node, property), HandBuiltModel.Literal(type), type);

        if(!autoGetter)
        {
            property.Getter!.ExpressionBody = new BackingFieldReferenceExpression(node, property);
        }

        property.UsesBackingField = true;
        return property;
    }

    private ClassType Inner()
    {
        var inner = HandBuiltModel.Class("Inner");
        inner.FieldsList.Add(new Field("Value", integer, OwnershipKind.Unrestricted, Public) { Initializer = HandBuiltModel.Literal(integer, 7L) });
        return inner;
    }

    private Property Qualified(ConcreteType owner, string name)
    {
        var contract = new AbstractType("IHeld", "Probe", new Scope(null), null, null) { Modifiers = Public };
        contract.PropertiesList.Add(new Property(name, integer, Public) { DeclaringType = contract, Getter = new PropertyAccessor(), Setter = new PropertyAccessor() });
        owner.BaseAbstractTypes.Add(contract);
        return new Property(name, integer, Public with { Accessibility = Accessibility.Private })
        {
            DeclaringType = owner,
            ImplementedClosing = contract,
            Getter = new PropertyAccessor { IsAuto = true },
            Setter = new PropertyAccessor { IsAuto = true },
        };
    }

    private static Property AutoProperty(string name, IMistType type, bool getOnly = false, bool isStatic = false)
    {
        return new Property(name, type, Public with { IsStatic = isStatic })
        {
            Getter = new PropertyAccessor { IsAuto = true },
            Setter = getOnly ? null : new PropertyAccessor { IsAuto = true },
        };
    }

    private static string Emit(ConcreteType type)
    {
        var writer = new CSharpWriter();
        var anyEmitted = false;

        DefaultEmitter.Emit(type, writer, new DiagnosticBag(), ref anyEmitted);

        return writer.ToString().Replace("\r\n", "\n", StringComparison.Ordinal);
    }
}