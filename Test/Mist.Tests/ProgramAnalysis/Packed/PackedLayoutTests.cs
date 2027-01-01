using System.Numerics;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Packed;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis.Packed;

[Trait("Tier", "2")]
public sealed class PackedLayoutTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void EnumNumbersAreUsedOnlyWhenEveryMemberKeepsItsIdentity(bool distinct)
    {
        var number = new StructType("Int32", "Standard", null, null, null) { Modifiers = new MemberModifiers { IsIntrinsic = true } };
        var type = new EnumType("Code", "Probe", null, null, null)
        {
            Assembly = new MistAssembly("Probe", MistAssemblyKind.Self),
            UnderlyingType = number,
        };
        type.MembersList.AddRange([
            new EnumMember("A", false, HandBuiltModel.Literal(number, 8)),
            new EnumMember("B", true, HandBuiltModel.Literal(number, distinct ? 9 : 8)),
            new EnumMember("C", false, HandBuiltModel.Literal(number, distinct ? 10 : 8)),
        ]);

        var shape = PackedShape.Of(type);

        Assert.Null(shape.Error);
        Assert.Equal(distinct ? 4 : 2, shape.Bits);
        Assert.Equal(distinct ? 9 : 1, shape.Default);
        Assert.Equal(distinct ? [8, 9, 10] : [0, 1, 2], shape.Variants!.Select(variant => (int)variant.Number));
    }

    [Fact]
    public void ATupleNewtypeCountsItsSynthesizedFieldsWithoutSyntaxNodes()
    {
        var number = Primitive("Int32");
        var clone = new TupleNewtype("Pair", "Probe", null, null)
        {
            Assembly = new MistAssembly("Probe", MistAssemblyKind.Self),
            Shape = new TupleType([number, number]),
        };
        clone.FieldsList.Add(new Field("tuple\u03bbItem1", number, default, default) { DeclaringType = clone });
        clone.FieldsList.Add(new Field("tuple\u03bbItem2", number, default, default) { DeclaringType = clone });

        var shape = PackedShape.Of(clone);

        Assert.Null(shape.Error);
        Assert.Equal(64, shape.Bits);
        Assert.Equal(new BigInteger[] { 0, 32 }, shape.Parts!.Select(part => part.Offset));
    }

    [Fact]
    public void EntriesKeepTheirOrderAndSkipsAcrossBytes()
    {
        var (type, region) = Packed(2);
        var flag = Add(type, region, "Flag", Primitive("Boolean"));
        region.Entries.Add(new PackedEntry(null, 8, HandBuiltModel.Node(2)));
        var value = Add(type, region, "Value", Primitive("Byte"));
        var layout = PackedLayout.Region(type, region);

        Assert.Equal(new BigInteger[] { 0, 9 }, layout.Parts.Select(part => part.Offset));
        Assert.Equal(17, layout.UsedBits);
        Assert.Same(value, PackedLayout.FirstOverflow(type, region)!.Member);
        Assert.Same(flag, layout.Parts[0].Member);
    }

    [Fact]
    public void AClosingSuppliesItsOwnWidthAndOverflowEntry()
    {
        var (type, region) = Packed(1);
        var parameter = new TypeParameter("T", 0, type.Scope, type);
        parameter.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Stampable));
        type.TypeParametersList.Add(parameter);
        _ = Add(type, region, "Ready", Primitive("Boolean"));
        var value = Add(type, region, "Value", parameter);
        var small = new ConstructedType(type, [Primitive("Boolean")]);
        var large = new ConstructedType(type, [Primitive("Int64")]);

        Assert.Equal(2, PackedLayout.Region(small, region).UsedBits);
        Assert.Null(PackedLayout.FirstOverflow(small, region));
        Assert.Equal(65, PackedLayout.Region(large, region).UsedBits);
        Assert.Same(value, PackedLayout.FirstOverflow(large, region)!.Member);
    }

    [Fact]
    public void BaseEntriesPrecedeOwnEntriesButItsLengthDoesNotPropagate()
    {
        var (parent, inherited) = Packed(8);
        _ = Add(parent, inherited, "First", Primitive("Boolean"));
        inherited.Entries.Add(new PackedEntry(null, 2, HandBuiltModel.Node(2)));
        var (child, own) = Packed(null);
        child.BaseType = parent;
        _ = Add(child, own, "Last", Primitive("Byte"));

        var layout = PackedLayout.Of(child);
        Assert.Equal(11, layout.Bits);
        Assert.Equal(new BigInteger[] { 0, 3 }, layout.Parts.Select(part => part.Offset));
    }

    [Fact]
    public void NumericCastsRequireAnExplicitExactFill()
    {
        var (type, region) = Packed(null);
        _ = Add(type, region, "Flag", Primitive("Boolean"));
        Assert.Contains("written", PackedCasts.Refusal(type, Primitive("Byte")), StringComparison.Ordinal);
        var (unfilled, explicitRegion) = Packed(1);
        _ = Add(unfilled, explicitRegion, "Flag", Primitive("Boolean"));
        Assert.Contains("_ : 7;", PackedCasts.Refusal(unfilled, Primitive("Byte")), StringComparison.Ordinal);
        explicitRegion.Entries.Add(new PackedEntry(null, 7, HandBuiltModel.Node(2)));
        Assert.Null(PackedCasts.Refusal(unfilled, Primitive("Byte")));
    }

    [Fact]
    public void NumericCastsRefuseLongRegionsAndNarrowNumbers()
    {
        var (large, _) = Packed(9);
        Assert.Contains("at most 8", PackedCasts.Refusal(large, Primitive("UInt64")), StringComparison.Ordinal);
        var (type, region) = Packed(2);
        _ = Add(type, region, "Value", Primitive("UInt16"));
        Assert.Contains("at least 16", PackedCasts.Refusal(type, Primitive("Byte")), StringComparison.Ordinal);
    }

    [Fact]
    public void ClassesAndAbstractTypesCannotOwnARegion()
    {
        var (_, region) = Packed(1);
        Assert.Contains("Only a struct", PackedStorageAnalyzer.DeclarationError(HandBuiltModel.Class("Bad"), region), StringComparison.Ordinal);
        Assert.Contains("Only a struct", PackedStorageAnalyzer.DeclarationError(new AbstractType("Bad", "Probe", null, null, null), region), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ARefStructTakesAGroupButIsNotPackedItself(bool wholeType)
    {
        var owner = new StructType("Confined", "Probe", null, null, null) { Modifiers = new MemberModifiers { IsRef = true } };
        var error = PackedStorageAnalyzer.DeclarationError(owner, new PackedRegion(HandBuiltModel.Node(), wholeType, null, null));

        Assert.Equal(wholeType, error?.Contains("ref struct is not stampable", StringComparison.Ordinal) ?? false);
    }

    [Fact]
    public void ReferencesRefuseAComponentEvenAtAWholeByteBoundary()
    {
        var (type, region) = Packed(1);
        var field = Add(type, region, "Value", Primitive("Byte"));
        var local = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("holder", type));
        var component = new MemberAccessExpression(HandBuiltModel.Node(), local, "Value", field.Type, member: new FieldResult(field, type, []));
        Assert.Null(StorageLocations.NotALocation(local));
        Assert.Equal("a packed field", StorageLocations.NotALocation(component));
        Assert.Null(StorageLocations.NotAssignable(component));
    }

    [Fact]
    public void OnlyAReadonlyCallIsAdmittedOnAComponent()
    {
        var (type, region) = Packed(8);
        var inner = new StructType("Inner", "Probe", null, null, null) { Assembly = new MistAssembly("Probe", MistAssemblyKind.Self) };
        var field = Add(type, region, "Value", inner);
        var local = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("holder", type));
        var component = new MemberAccessExpression(HandBuiltModel.Node(), local, "Value", field.Type, member: new FieldResult(field, type, []));
        var method = new Method("Change", Primitive("Int32"), [], default) { DeclaringType = inner };
        var callee = new MemberAccessExpression(HandBuiltModel.Node(), component, "Change", method.ReturnType, member: new MethodGroupResult([method]));
        var call = new InvocationExpression(HandBuiltModel.Node(), callee, [], method.ReturnType, method, []);

        Assert.Null(ReadonlyLocalReceivers.MutableCall(new FlowGraphs(), call, _ => true));
        Assert.Equal(ProgramAnalysisDiagnostics.ReadonlyParameterCallsMutable, ReadonlyLocalReceivers.MutableCall(new FlowGraphs(), call, _ => false)!.Value.Diagnostic);
    }

    [Fact]
    public void AutoEqualityDoesNotConvertDifferentPackedTypes()
    {
        var (first, _) = Packed(1);
        var second = new StructType("Other", "Probe", null, null, null);
        second.PackedRegions.Add(new PackedRegion(HandBuiltModel.Node(), true, 1, null));
        Assert.True(PackedStorage.Compares(first, first));
        Assert.False(PackedStorage.Compares(first, second));
    }

    [Theory]
    [InlineData(false, 64)]
    [InlineData(true, 63)]
    public void UnsignedRefinementsDistinguishAnOpenHighEndFromLongMax(bool bounded, int bits)
    {
        var number = Primitive("UInt64");
        var low = new ComparisonPattern(HandBuiltModel.Node(), number, ComparisonKind.GreaterThanOrEqual, HandBuiltModel.Literal(number, 0UL));
        var high = new ComparisonPattern(HandBuiltModel.Node(), number, ComparisonKind.LessThanOrEqual, HandBuiltModel.Literal(number, (ulong)long.MaxValue));
        var refined = new RefinedType(number, HandBuiltModel.Node())
        {
            Predicate = bounded ? new ConjunctionPattern(HandBuiltModel.Node(), number, [low, high]) : low,
        };
        Assert.Null(PackedShape.Of(refined).Error);
        Assert.Equal(bits, PackedShape.Of(refined).Bits);
    }

    private static (StructType Type, PackedRegion Region) Packed(int? bytes)
    {
        var type = new StructType("Packet", "Probe", null, null, null) { Assembly = new MistAssembly("Probe", MistAssemblyKind.Self) };
        var region = new PackedRegion(HandBuiltModel.Node(), true, bytes is { } length ? new BigInteger(length) : null, null);
        type.PackedRegions.Add(region);
        return (type, region);
    }

    private static Field Add(StructType type, PackedRegion region, string name, IMistType fieldType)
    {
        var field = new Field(name, fieldType, default, default) { DeclaringType = type, DeclarationNode = HandBuiltModel.Node() };
        type.FieldsList.Add(field);
        region.Entries.Add(new PackedEntry(field, 0, field.DeclarationNode));
        return field;
    }

    private static StructType Primitive(string name)
    {
        return new StructType(name, "Standard", null, null, null) { Modifiers = new MemberModifiers { IsIntrinsic = true } };
    }
}