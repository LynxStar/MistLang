using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

/// <summary>
/// A union is the canonical SET of its constituents: nested unions are flattened before duplicates are
/// dropped. The emitter discovers carrier structs by reading <see cref="TypeInterner.UnionTypes"/>, so
/// each assertion on it is also a claim about the emitted carriers.
/// </summary>
[Trait("Tier", "1")]
public sealed class UnionAndFunctionTypeInterningTests
{
    private static readonly ClassType Integer = new("Int32", "Standard", new Scope(null), null, null);
    private static readonly ClassType Text = new("String", "Standard", new Scope(null), null, null);
    private static readonly ClassType Flag = new("Boolean", "Standard", new Scope(null), null, null);

    [Fact]
    public void ANestedUnionRepeatingAConstituent_IsTheFlatUnionAndOneCarrier()
    {
        var interner = new TypeInterner();
        var flat = interner.GetOrCreateUnionType([Integer, Text]);

        var nested = interner.GetOrCreateUnionType([flat, Text]);

        Assert.Same(flat, nested);
        Assert.Same(flat, Assert.Single(interner.UnionTypes));
    }

    [Fact]
    public void ASetLeavingOneConstituent_IsThatTypeBareAndNoCarrier()
    {
        var interner = new TypeInterner();

        Assert.Same(Integer, interner.GetOrCreateUnionType([Integer, Integer]));
        Assert.Empty(interner.UnionTypes);
    }

    [Fact]
    public void TuplesOfOneShapeUnderDifferentNames_AreOneConstituentWithoutNames()
    {
        var shape = new TupleType([Integer, Text]);
        var first = new NamedTupleType(shape, ["x", "y"]);
        var second = new NamedTupleType(shape, ["a", "b"]);

        Assert.Same(shape, Assert.Single(UnionType.NormalizeConstituents([first, second])));
        Assert.Same(shape, Assert.Single(UnionType.NormalizeConstituents([first, shape])));
        Assert.Equal([shape, Flag], UnionType.NormalizeConstituents([first, Flag, second]));
    }

    [Fact]
    public void TuplesOfOneShapeUnderTheSameNames_KeepTheirNames()
    {
        var shape = new TupleType([Integer, Text]);
        var first = new NamedTupleType(shape, ["x", "y"]);

        Assert.Same(first, Assert.Single(UnionType.NormalizeConstituents([first, new NamedTupleType(shape, ["x", "y"])])));
    }

    [Fact]
    public void TupleNamesAreIgnoredInsideQualificationsConstructionsFunctionsAndUnions()
    {
        var shape = new TupleType([Integer, Text]);
        var first = new NamedTupleType(shape, ["x", "y"]);
        var second = new NamedTupleType(shape, ["a", "b"]);
        var box = new ClassType("Box<>", "Demo", new Scope(null), null, null);

        assertOne(tuple => new QualifiedType(tuple, OwnershipKind.Borrowed));
        assertOne(tuple => new ConstructedType(box, [tuple]));
        assertOne(tuple => new FunctionType([tuple], Flag));
        assertOne(tuple => new ConstructedType(box, [new UnionType([tuple, Flag])]));

        void assertOne(Func<IMistType, IMistType> holding)
        {
            _ = Assert.Single(UnionType.NormalizeConstituents([holding(first), holding(second)]));
        }
    }

    [Fact]
    public void ConstituentsDifferingInMoreThanTupleNames_AllSurvive()
    {
        var shape = new TupleType([Integer, Text]);
        var named = new NamedTupleType(shape, ["x", "y"]);
        var other = new NamedTupleType(new TupleType([Integer, Flag]), ["x", "y"]);

        Assert.Equal(2, UnionType.NormalizeConstituents([named, other]).Count);
        Assert.Equal(3, UnionType.NormalizeConstituents(
            [named, new QualifiedType(named, OwnershipKind.Borrowed), new QualifiedType(shape, OwnershipKind.Frozen)]).Count);
        Assert.Equal(2, UnionType.NormalizeConstituents(
            [new FunctionType([named], Flag), new FunctionType([shape], Flag, isPure: true)]).Count);
    }

    [Fact]
    public void TwoClosingsOfOneParameterizedRefinement_AreTwoConstituents()
    {
        var declared = HandBuiltModel.Refined(Integer, "Below");
        var bound = new TypeParameter("N", 0, new Scope(null), Text);
        var three = new RefinedType(declared, Integer, new Dictionary<TypeParameter, IMistType> { [bound] = new LiftedType(Integer, 3) });
        var fifty = new RefinedType(declared, Integer, new Dictionary<TypeParameter, IMistType> { [bound] = new LiftedType(Integer, 50) });

        Assert.Equal(2, UnionType.NormalizeConstituents([three, fifty]).Count);
    }

    [Fact]
    public void SamenessOfUnionsIsSymmetric_WhereOneRepeatsAShape()
    {
        var shape = new TupleType([Integer, Text]);
        var repeating = new UnionType([new NamedTupleType(shape, ["x", "y"]), new NamedTupleType(shape, ["a", "b"])]);
        var wider = new UnionType([shape, Flag]);

        Assert.False(TypeIdentity.Same(repeating, wider));
        Assert.False(TypeIdentity.Same(wider, repeating));
        Assert.True(TypeIdentity.Same(wider, new UnionType([Flag, new NamedTupleType(shape, ["a", "b"])])));
    }

    [Fact]
    public void FunctionTypesSharingTheirParameters_AreDistinctByTheirResult()
    {
        var interner = new TypeInterner();
        var toFlag = interner.GetOrCreateFunctionType([Integer], Flag);

        var toText = interner.GetOrCreateFunctionType([Integer], Text);

        Assert.NotSame(toFlag, toText);
        Assert.Same(Text, toText.ReturnType);
    }
}