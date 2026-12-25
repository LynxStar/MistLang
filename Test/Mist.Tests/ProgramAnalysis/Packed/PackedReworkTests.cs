using System.Numerics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Packed;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis.Packed;

public sealed class PackedReworkTests
{
    [Fact]
    [Trait("Tier", "1")]
    public void IntrinsicSourceDeclarationsUseTheirImportedFields()
    {
        var type = new StructType("Index", "Standard", null, null, null)
        {
            Assembly = new MistAssembly("Standard", MistAssemblyKind.Standard),
            Modifiers = new MemberModifiers { IsIntrinsic = true },
            ClrMetadataName = "System.Index",
            ImportedStorage = new StorageLayout(true, [new StorageField("_value", Primitive("Int32"))]),
        };
        type.PropertiesList.Add(new Property("Value", Primitive("Int32"), default));
        type.PropertiesList.Add(new Property("IsFromEnd", Primitive("Boolean"), default));

        var shape = PackedShape.Of(type);

        Assert.Null(shape.Error);
        Assert.Equal(32, shape.Bits);
        Assert.Equal("_value", Assert.Single(shape.Parts!).Name);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void NestedTypesUseTheirEnclosingArgumentsInLayout()
    {
        var outer = HandBuiltModel.Class("Box<>");
        var parameter = DeclarationFragments.Parameter(outer, outer.Scope, "T");
        parameter.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Stampable));
        var inner = new StructType("Inner", "Probe", outer.Scope, outer, null)
        {
            Assembly = new MistAssembly("Probe", MistAssemblyKind.Self),
        };
        var region = new PackedRegion(HandBuiltModel.Node(), true, null, null);
        inner.PackedRegions.Add(region);
        region.Entries.Add(new PackedEntry(new Field("Value", parameter, default, default), 0, HandBuiltModel.Node()));
        var closed = new ConstructedType(inner, [], new ConstructedType(outer, [Primitive("Int32")]));

        Assert.Equal(32, PackedLayout.Of(closed).Bits);
        Assert.Equal("integer", Assert.Single(PackedLayout.Of(closed).Parts).Shape.Kind);
    }

    [Theory]
    [InlineData("Int16", null)]
    [InlineData("Byte", "_ : 16;")]
    [Trait("Tier", "1")]
    public void NumericCastsDeferOnlyUntilTheirLayoutIsClosed(string argument, string? refusal)
    {
        var (owner, parameter) = GenericPacket();
        var number = Primitive("Int32");
        Assert.Null(PackedCasts.Refusal(owner, number));
        var closed = PackedGenericCasts.Close(owner, TypeSubstitution.ForParameters([parameter], [Primitive(argument)]));
        var error = PackedCasts.Refusal(closed, number);
        if(refusal is null)
        {
            Assert.Null(error);
        }
        else
        {
            Assert.Contains(refusal, error, StringComparison.Ordinal);
        }
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AByteCanSupplyAWordButCannotReceiveOne()
    {
        var type = HandBuiltModel.Struct("Word");
        var region = new PackedRegion(HandBuiltModel.Node(), true, 2, null);
        type.PackedRegions.Add(region);
        region.Entries.Add(new PackedEntry(new Field("Value", Primitive("UInt16"), default, default), 0, HandBuiltModel.Node()));

        Assert.Null(PackedCasts.Refusal(Primitive("Byte"), type));
        Assert.Contains("at least 16", PackedCasts.Refusal(type, Primitive("Byte")), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Tier", "2")]
    public void ComputedPropertiesEndAComponentPath(bool usesStorage)
    {
        var (root, inner) = Component();
        var property = new Property("Double", Primitive("Int32"), default)
        {
            DeclaringType = inner,
            UsesBackingField = usesStorage,
            Getter = new PropertyAccessor(),
            Setter = new PropertyAccessor(),
        };
        var reached = new MemberAccessExpression(HandBuiltModel.Node(), root, property.Name, property.Type,
            member: new PropertyResult(property, inner, []));

        Assert.Null(PackedComponents.Root(reached));
        Assert.Contains("packed field", StorageLocations.NotAssignable(reached), StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AClassReturnedFromAComputedPropertyKeepsItsOwnLocations()
    {
        var (root, inner) = Component();
        var reference = HandBuiltModel.Class("Box");
        var property = new Property("Owner", reference, default) { DeclaringType = inner };
        var reached = new MemberAccessExpression(HandBuiltModel.Node(), root, property.Name, reference,
            member: new PropertyResult(property, inner, []));
        var field = new Field("Number", Primitive("Int32"), default, default) { DeclaringType = reference };
        var target = new MemberAccessExpression(HandBuiltModel.Node(), reached, field.Name, field.Type,
            member: new FieldResult(field, reference, []));

        Assert.Null(PackedComponents.Root(target));
        Assert.Null(StorageLocations.NotAssignable(target));
        Assert.Null(StorageLocations.NotALocation(target));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AnInheritedOperatorDoesNotBlockAutomaticSameTypeEquality()
    {
        var boolean = Primitive("Boolean");
        var parent = HandBuiltModel.Struct("Parent");
        parent.PackedRegions.Add(new PackedRegion(HandBuiltModel.Node(), true, null, null));
        parent.OperatorsList.Add(new Operator(OperatorKind.EqualEqual, boolean,
            [new Parameter("left", parent), new Parameter("right", parent)], new MemberModifiers { Accessibility = Accessibility.Public, IsStatic = true })
        {
            DeclaringType = parent,
        });
        var child = HandBuiltModel.Struct("Child");
        child.BaseType = parent;
        child.PackedRegions.Add(new PackedRegion(HandBuiltModel.Node(), true, null, null));

        var choice = OperatorAdmissibility.Binary(BinaryOperatorKind.Equal, child, child, _ => boolean);

        Assert.Same(boolean, choice.Type);
        Assert.Null(choice.Selected);
        Assert.Null(OperatorAdmissibility.Binary(BinaryOperatorKind.Equal, child, parent, _ => boolean).Type);
    }

    [Theory]
    [InlineData(300000000, false)]
    [InlineData(int.MaxValue, false)]
    [InlineData(5000000000L, true)]
    [Trait("Tier", "1")]
    public void BackendRefusalsDistinguishRepresentableByteCounts(long bytes, bool refused)
    {
        var type = HandBuiltModel.Struct("Large");
        var layout = new PackedLayout(type, new BigInteger(bytes) * 8, 0, []);

        Assert.Equal(refused, PackedStorageAnalyzer.RepresentationError(layout) is not null);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void CallableClosingsCarrySubstitutionsThroughAWrapper()
    {
        var owner = HandBuiltModel.Class("Program");
        var target = DeclarationFragments.Method(owner, "Target", Primitive("Int32"));
        var t = DeclarationFragments.Parameter(target, target.Scope, "T");
        var wrapper = DeclarationFragments.Method(owner, "Wrapper", Primitive("Int32"));
        var u = DeclarationFragments.Parameter(wrapper, wrapper.Scope, "U");
        var nested = new CallableUse(new MemberClosing(target.Scope, TypeSubstitution.ForMethod(target, [u]), HandBuiltModel.Node(), wrapper.Scope));
        var seed = new CallableUse(new MemberClosing(wrapper.Scope, TypeSubstitution.ForMethod(wrapper, [Primitive("Int16")]), HandBuiltModel.Node()));
        var calls = new List<MemberClosing>();

        _ = new DeclarationClosings(new ClosingDependencies([nested]), new TypeInterner()).Reach([seed], calls.Add).ToList();

        var closing = Assert.Single(calls, call => ReferenceEquals(call.Target, target.Scope));
        Assert.Equal("Standard.Int16", closing.Substitution.Apply(t, null).FullyQualifiedName);
    }

    private static (StructType Owner, TypeParameter Parameter) GenericPacket()
    {
        var owner = HandBuiltModel.Struct("Packet<>");
        var parameter = DeclarationFragments.Parameter(owner, owner.Scope, "T");
        parameter.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Stampable));
        var region = new PackedRegion(HandBuiltModel.Node(), true, 4, null);
        owner.PackedRegions.Add(region);
        foreach(var name in new[] { "First", "Second" })
        {
            region.Entries.Add(new PackedEntry(new Field(name, parameter, default, default), 0, HandBuiltModel.Node()));
        }

        return (owner, parameter);
    }

    private static (Expression Root, StructType Inner) Component()
    {
        var owner = HandBuiltModel.Struct("Packed");
        var inner = HandBuiltModel.Struct("Inner");
        var region = new PackedRegion(HandBuiltModel.Node(), true, null, null);
        owner.PackedRegions.Add(region);
        var field = new Field("Part", inner, default, default) { DeclaringType = owner };
        region.Entries.Add(new PackedEntry(field, 0, HandBuiltModel.Node()));
        var local = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("value", owner));
        return (new MemberAccessExpression(HandBuiltModel.Node(), local, field.Name, inner, member: new FieldResult(field, owner, [])), inner);
    }

    private static StructType Primitive(string name)
    {
        return new StructType(name, "Standard", null, null, null) { Modifiers = new MemberModifiers { IsIntrinsic = true } };
    }
}