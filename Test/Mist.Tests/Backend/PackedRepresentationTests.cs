using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class PackedRepresentationTests
{
    [Fact]
    public void NestedPackedStorageRequiresItsGenericEnclosingDeclarations()
    {
        var outer = HandBuiltModel.Class("Box<>");
        _ = DeclarationFragments.Parameter(outer, outer.Scope, "T");
        var inner = new StructType("Inner", "Probe", outer.Scope, outer, null);
        inner.PackedRegions.Add(new PackedRegion(HandBuiltModel.Node(), true, null, null));

        Assert.Equal(new MemberType[] { inner, outer }, UnionSpecialization.PackedDeclarations([outer, inner]));
    }

    [Fact]
    public void AnOrdinaryGenericComponentRequiresClosedCodecs()
    {
        var holder = HandBuiltModel.Struct("Holder<>");
        holder.Assembly = new MistAssembly("Probe", MistAssemblyKind.Self);
        var parameter = DeclarationFragments.Parameter(holder, holder.Scope, "T");
        parameter.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Stampable));
        holder.FieldsList.Add(new Field("Item", parameter, default, default) { DeclarationNode = HandBuiltModel.Node() });
        var number = new StructType("Byte", "Standard", null, null, null) { Modifiers = new MemberModifiers { IsIntrinsic = true } };
        var owner = HandBuiltModel.Struct("Packet");
        var region = new PackedRegion(HandBuiltModel.Node(), true, null, null);
        region.Entries.Add(new PackedEntry(new Field("Held", new ConstructedType(holder, [number]), default, default), 0, HandBuiltModel.Node()));
        owner.PackedRegions.Add(region);

        Assert.Contains(holder, UnionSpecialization.PackedDeclarations([owner, holder]));
    }

    [Fact]
    public void GeneratedPathsStayInternalAndDoNotNamePrivateNestedTypes()
    {
        var owner = HandBuiltModel.Struct("Packet");
        var inner = HandBuiltModel.Struct("Part");
        var hidden = new StructType("Hidden", "Probe", inner.Scope, inner, null)
        {
            Modifiers = new MemberModifiers { Accessibility = Accessibility.Private },
        };
        var byteType = new StructType("Byte", "Standard", null, null, null) { Modifiers = new MemberModifiers { IsIntrinsic = true } };
        inner.FieldsList.Add(new Field("Secret", hidden, default, default) { DeclarationNode = HandBuiltModel.Node() });
        inner.FieldsList.Add(new Field("Visible", byteType, default, default) { DeclarationNode = HandBuiltModel.Node() });
        var region = new PackedRegion(HandBuiltModel.Node(), true, null, null);
        owner.PackedRegions.Add(region);
        region.Entries.Add(new PackedEntry(new Field("Part", inner, default, default), 0, HandBuiltModel.Node()));
        using var packing = PackedEmitter.Enter(owner, null);
        var writer = new CSharpWriter();

        PackedEmitter.EmitStorage("Packet", writer);

        var text = writer.ToString();
        Assert.Contains("internal byte ", text, StringComparison.Ordinal);
        Assert.DoesNotContain("public byte \u01c0Packed_", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Hidden \u01c0Packed_", text, StringComparison.Ordinal);
        Assert.DoesNotContain("InlineArray", text, StringComparison.Ordinal);
        Assert.Contains("Pack = 1", text, StringComparison.Ordinal);
    }

    [Fact]
    public void PackedStorageHasATypedZeroEvenWhenARefinementIsNotDefaultable()
    {
        var owner = HandBuiltModel.Struct("Packet<>");
        var parameter = DeclarationFragments.Parameter(owner, owner.Scope, "T");
        parameter.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Stampable));
        owner.PackedRegions.Add(new PackedRegion(HandBuiltModel.Node(), true, null, null));
        var number = new StructType("Int32", "Standard", null, null, null) { Modifiers = new MemberModifiers { IsIntrinsic = true } };
        var refined = new RefinedType(number, HandBuiltModel.Node());
        var closed = new ConstructedType(owner, [refined]);

        Assert.StartsWith("default(", DefaultSynthesis.StorageZero(closed), StringComparison.Ordinal);
    }

    [Fact]
    public void InheritedObjectEqualityAndHashingAreNotEmittedTwice()
    {
        var built = new HandBuiltModel();
        var ancestor = HandBuiltModel.Struct("Ancestor");
        ancestor.MethodsList.Add(new Method("Equals", built.Type("Boolean"),
            [new Parameter("other", new ClassType("Object", "System", null, null, null))], default));
        ancestor.MethodsList.Add(new Method("GetHashCode", built.Type("Int32"), [], default));
        var owner = HandBuiltModel.Struct("Packet");
        owner.BaseType = ancestor;
        owner.PackedRegions.Add(new PackedRegion(HandBuiltModel.Node(), true, null, null));
        var flattened = new StructFlattener(new DiagnosticBag()).Flatten(owner);
        using var packing = PackedEmitter.Enter(owner, flattened);
        var writer = new CSharpWriter();

        PackedEmitter.EmitStorage("Packet", writer);

        Assert.DoesNotContain("Equals(object?", writer.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("GetHashCode()", writer.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void AutomaticEqualitySuppliesATypedInterfaceWithoutReplacingAWrittenOverload()
    {
        var owner = HandBuiltModel.Struct("Packet");
        owner.PackedRegions.Add(new PackedRegion(HandBuiltModel.Node(), true, null, null));
        owner.MethodsList.Add(new Method("Equals", new HandBuiltModel().Type("Boolean"), [new Parameter("other", owner)], default));
        using var packing = PackedEmitter.Enter(owner, null);
        var writer = new CSharpWriter();

        PackedEmitter.EmitStorage("Packet", writer);

        var text = writer.ToString();
        Assert.Contains("IEquatable<Packet>.Equals(Packet other)", text, StringComparison.Ordinal);
        Assert.DoesNotContain("public readonly bool Equals(Packet other)", text, StringComparison.Ordinal);
        Assert.Contains("Equals(object? other)", text, StringComparison.Ordinal);
    }

    [Fact]
    public void AWrittenEquatableConformanceKeepsItsOwnImplementation()
    {
        var owner = HandBuiltModel.Struct("Packet");
        owner.PackedRegions.Add(new PackedRegion(HandBuiltModel.Node(), true, null, null));
        var equatable = new AbstractType("IEquatable<>", "System", owner.Scope, null, null);
        _ = DeclarationFragments.Parameter(equatable, equatable.Scope, "T");
        owner.BaseAbstractTypes.Add(new ConstructedType(equatable, [owner]));
        using var packing = PackedEmitter.Enter(owner, null);
        var writer = new CSharpWriter();

        PackedEmitter.EmitStorage("Packet", writer);

        Assert.False(PackedEmitter.OffersEquatable);
        Assert.DoesNotContain("IEquatable", writer.ToString(), StringComparison.Ordinal);
        Assert.Contains("Equals(object? other)", writer.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void StaticObjectEqualityKeepsItsCallableBesideTheGeneratedOverride(bool inherited, bool readonlyParameter)
    {
        var built = new HandBuiltModel();
        var owner = HandBuiltModel.Struct("Packet");
        var declaring = inherited ? HandBuiltModel.Struct("Ancestor") : owner;
        if(inherited)
        {
            owner.BaseType = declaring;
        }

        owner.PackedRegions.Add(new PackedRegion(HandBuiltModel.Node(), true, null, null));
        var method = new Method("Equals", built.Type("Boolean"),
            [new Parameter("other", new ClassType("Object", "System", null, null, null), new ParameterModifier(readonlyParameter, false, default, default))], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = declaring,
        };
        declaring.MethodsList.Add(method);
        using var names = OverloadNames.Enter(OverloadNames.Families([declaring, owner], []), [declaring, owner]);
        using var packing = PackedEmitter.Enter(owner, new StructFlattener(new DiagnosticBag()).Flatten(owner));
        var writer = new CSharpWriter();

        PackedEmitter.EmitStorage("Packet", writer);
        var signature = MethodEmitter.EmitSignature(method, new DiagnosticBag(), out var callName);

        Assert.Contains("Equals(object?", writer.ToString(), StringComparison.Ordinal);
        Assert.NotEqual("Equals", callName);
        Assert.Equal(OverloadNames.Spelled(method), callName);
        Assert.Contains(callName + "(", signature, StringComparison.Ordinal);
        Assert.Equal(callName, OverloadNames.Copied(method));
    }
}