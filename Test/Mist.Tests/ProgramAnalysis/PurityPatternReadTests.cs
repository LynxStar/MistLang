// What a pure scope reads through a pattern, a counted slice and an index, and what each refusal names
// (specs/purity/requirements.md Requirements 7, 8.1 and 10; the judge table in specs/purity/design.md).

using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

public sealed class PurityPatternReadTests
{
    private readonly PurityFragments fixture = new();

    private const string ReadsMutable = "MIST0138";
    private const string CallsImpure = "MIST0139";

    [Fact]
    [Trait("Tier", "2")]
    public void CountedListPatternSlicesThroughAnImpureSliceMethod()
    {
        PurityAssertions.Refused(fixture.CountedListPatternSlice(impureCount: false, PurityFragments.SliceThrough.ImpureMethod), CallsImpure, "call 'Slice'");
    }

    [Fact]
    [Trait("Tier", "2")]
    public void CountedListPatternSlicesThroughAnImpureRangeIndexer()
    {
        PurityAssertions.Refused(fixture.CountedListPatternSlice(impureCount: false, PurityFragments.SliceThrough.ImpureRangeIndexer), CallsImpure, "read 'this[]'");
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ACountedListPatternWhoseMembersArePureIsAdmitted()
    {
        Assert.Empty(fixture.CountedListPatternSlice(impureCount: false, PurityFragments.SliceThrough.PureMethod));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ACountRefusedForTheListPatternIsNotRefusedAgainForItsSlice()
    {
        PurityAssertions.Refused(fixture.CountedListPatternSlice(impureCount: true, PurityFragments.SliceThrough.ImpureMethod), CallsImpure, "read 'Count'");
    }

    [Fact]
    [Trait("Tier", "2")]
    public void EveryOperandOfADisjunctionIsJudged()
    {
        PurityAssertions.Refused(fixture.DisjunctionReadsAMutableFieldInItsSecondOperand(), ReadsMutable, "field 'Level'");
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ASubpatternWhoseMemberTheBinderRefusedReadsNothing()
    {
        Assert.Empty(fixture.PropertyPatternNamesAStaticFieldTheBinderRefused());
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(PatternStorageShape.Struct, PatternStorageHolder.Static, false)]
    [InlineData(PatternStorageShape.Tuple, PatternStorageHolder.Static, false)]
    [InlineData(PatternStorageShape.Struct, PatternStorageHolder.This, false)]
    [InlineData(PatternStorageShape.Tuple, PatternStorageHolder.This, false)]
    [InlineData(PatternStorageShape.Struct, PatternStorageHolder.Parameter, false)]
    [InlineData(PatternStorageShape.Tuple, PatternStorageHolder.Parameter, false)]
    [InlineData(PatternStorageShape.Struct, PatternStorageHolder.Static, true)]
    [InlineData(PatternStorageShape.Tuple, PatternStorageHolder.Static, true)]
    [InlineData(PatternStorageShape.StructInStruct, PatternStorageHolder.Static, false)]
    [InlineData(PatternStorageShape.TupleInStruct, PatternStorageHolder.Static, false)]
    [InlineData(PatternStorageShape.StructInTuple, PatternStorageHolder.Static, false)]
    [InlineData(PatternStorageShape.TupleInTuple, PatternStorageHolder.Static, true)]
    [InlineData(PatternStorageShape.StructAtAPosition, PatternStorageHolder.Static, false)]
    [InlineData(PatternStorageShape.TupleAtAPosition, PatternStorageHolder.Static, true)]
    [InlineData(PatternStorageShape.OptionalStruct, PatternStorageHolder.Static, false)]
    [InlineData(PatternStorageShape.OptionalStruct, PatternStorageHolder.This, true)]
    [InlineData(PatternStorageShape.OptionalTuple, PatternStorageHolder.Static, false)]
    [InlineData(PatternStorageShape.OptionalStructTestedByType, PatternStorageHolder.Parameter, false)]
    [InlineData(PatternStorageShape.OptionalStructInStruct, PatternStorageHolder.Static, false)]
    [InlineData(PatternStorageShape.OptionalStructAtAPosition, PatternStorageHolder.Static, false)]
    public void APropertyPatternOverAValueInAReadonlyFieldIsAdmitted(PatternStorageShape shape, PatternStorageHolder heldIn, bool switched)
    {
        Assert.Empty(new PurityFragments().StoredPatternRead(shape, heldIn, isReadonly: true, switched));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(PatternStorageShape.Struct, PatternStorageHolder.Static, false, "field 'K'")]
    [InlineData(PatternStorageShape.Tuple, PatternStorageHolder.Static, false, "field 'K'")]
    [InlineData(PatternStorageShape.StructInStruct, PatternStorageHolder.This, false, "field 'K'")]
    [InlineData(PatternStorageShape.StructAtAPosition, PatternStorageHolder.Parameter, false, "field 'K'")]
    [InlineData(PatternStorageShape.OptionalStruct, PatternStorageHolder.Static, false, "field 'K'")]
    [InlineData(PatternStorageShape.OptionalStructTestedByType, PatternStorageHolder.Static, false, "field 'K'")]
    [InlineData(PatternStorageShape.OptionalObject, PatternStorageHolder.Static, true, "field 'N'")]
    [InlineData(PatternStorageShape.StructInUnion, PatternStorageHolder.Static, true, "the 'Point' boxed in 'K'")]
    [InlineData(PatternStorageShape.StructInOptionalUnion, PatternStorageHolder.Static, true, "the 'Point' boxed in 'K'")]
    [InlineData(PatternStorageShape.BoxedReference, PatternStorageHolder.Static, true, "field 'N'")]
    [InlineData(PatternStorageShape.BoxedReference, PatternStorageHolder.This, true, "field 'N'")]
    [InlineData(PatternStorageShape.ObjectInStruct, PatternStorageHolder.Static, true, "field 'N'")]
    [InlineData(PatternStorageShape.ObjectInTuple, PatternStorageHolder.Static, true, "field 'N'")]
    [InlineData(PatternStorageShape.ObjectAtAPosition, PatternStorageHolder.Static, true, "field 'N'")]
    [InlineData(PatternStorageShape.StructInObject, PatternStorageHolder.Static, true, "field 'Held'")]
    public void APropertyPatternThatReachesAnUnstableFieldIsRefusedOnceAtThatField(PatternStorageShape shape, PatternStorageHolder heldIn, bool isReadonly, string named)
    {
        var finding = Assert.Single(new PurityFragments().StoredPatternRead(shape, heldIn, isReadonly));

        Assert.Equal(ReadsMutable, finding.Number.Value);
        Assert.Contains($"Cannot read {named}", finding.Message, StringComparison.Ordinal);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(PatternStorageShape.Struct, false)]
    [InlineData(PatternStorageShape.Struct, true)]
    [InlineData(PatternStorageShape.StructInStruct, false)]
    [InlineData(PatternStorageShape.StructInStruct, true)]
    public void AStructAPatternBindsFromAReadonlyFieldIsTheScopesOwnCopy(PatternStorageShape shape, bool switched)
    {
        Assert.Empty(new PurityFragments().BoundRead(shape, isReadonly: true, switched));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(PatternStorageShape.Struct, false, "field 'K'")]
    [InlineData(PatternStorageShape.StructInStruct, false, "field 'K'")]
    [InlineData(PatternStorageShape.BoxedReference, true, "field 'N'")]
    public void ABindingIsRefusedOnceWhereItsMatchOrItsObjectReadsAnUnstableField(PatternStorageShape shape, bool isReadonly, string named)
    {
        var finding = Assert.Single(new PurityFragments().BoundRead(shape, isReadonly));

        Assert.Equal(ReadsMutable, finding.Number.Value);
        Assert.Contains($"Cannot read {named}", finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void PureGetterReadsTheBackingFieldOfAGetOnlyProperty()
    {
        Assert.Empty(fixture.PureGetterReadsItsBackingField(setter: null));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void PureGetterReadsTheBackingFieldOfAnInitOnlyProperty()
    {
        Assert.Empty(fixture.PureGetterReadsItsBackingField(new PropertyAccessor { IsInit = true }));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void PureGetterReadsTheBackingFieldOfASettableProperty()
    {
        var findings = fixture.PureGetterReadsItsBackingField(new PropertyAccessor());

        Assert.Equal(ReadsMutable, Assert.Single(findings.DefaultIfEmpty())?.Number.Value);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AnElementOfAReadonlyValueHeldInAStableFieldIsAdmitted()
    {
        Assert.Empty(fixture.PureMethodIndexesAReadonlyValueHeldInAStableField());
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false, true, "an element of 'w.Buf'", 38)]
    [InlineData(true, true, "an element of 'Buf'", 38)]
    [InlineData(false, false, "field 'Buf'", 20)]
    public void ASpanFieldReadPointsAtTheOperationThatReadsMutableStorage(bool throughThis, bool isReadonly, string operation, int column)
    {
        var finding = Assert.Single(new PurityFragments().SpanFieldRead(throughThis, isReadonly));

        Assert.Equal(ReadsMutable, finding.Number.Value);
        Assert.Contains($"Cannot read {operation}", finding.Message, StringComparison.Ordinal);
        Assert.Equal("hand-built.mist", finding.Location.Path);
        Assert.Equal(column, finding.Position().Start.Column);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(SpanReceiverMember.MutableField, ReadsMutable, "read field 'Inner'", 12)]
    [InlineData(SpanReceiverMember.ImpureGetter, CallsImpure, "read 'Inner'", 12)]
    [InlineData(SpanReceiverMember.ReadonlyField, ReadsMutable, "read an element of 'w.Inner.Buf'", 38)]
    public void ASpanElementReadPreservesARefusalInItsReceiverChain(SpanReceiverMember innerMember, string number, string operation, int column)
    {
        var finding = Assert.Single(new PurityFragments().NestedSpanFieldRead(innerMember));

        Assert.Equal(number, finding.Number.Value);
        Assert.Contains($"Cannot {operation}", finding.Message, StringComparison.Ordinal);
        Assert.Equal("hand-built.mist", finding.Location.Path);
        Assert.Equal(column, finding.Position().Start.Column);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void Allocation()
    {
        var finding = Assert.Single(fixture.NoisyTriggeredBy(PurityFragments.NoisyTrigger.Allocation));

        Assert.Equal(CallsImpure, finding.Number.Value);
        Assert.Contains($"{"call the constructor of 'Noisy'"}, which runs the static initializers of 'Noisy',", finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void BareStaticField()
    {
        var finding = Assert.Single(fixture.NoisyTriggeredBy(PurityFragments.NoisyTrigger.BareStaticField));

        Assert.Equal(CallsImpure, finding.Number.Value);
        Assert.Contains($"{"read 'Seed'"}, which runs the static initializers of 'Noisy',", finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void BareStaticProperty()
    {
        var finding = Assert.Single(fixture.NoisyTriggeredBy(PurityFragments.NoisyTrigger.BareStaticProperty));

        Assert.Equal(CallsImpure, finding.Number.Value);
        Assert.Contains($"{"read 'Level'"}, which runs the static initializers of 'Noisy',", finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void UnaryOperator()
    {
        var finding = Assert.Single(fixture.NoisyTriggeredBy(PurityFragments.NoisyTrigger.UnaryOperator));

        Assert.Equal(CallsImpure, finding.Number.Value);
        Assert.Contains($"{"call operator -"}, which runs the static initializers of 'Noisy',", finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ExplicitConversion()
    {
        var finding = Assert.Single(fixture.NoisyTriggeredBy(PurityFragments.NoisyTrigger.ExplicitConversion));

        Assert.Equal(CallsImpure, finding.Number.Value);
        Assert.Contains($"{"call the conversion to 'int'"}, which runs the static initializers of 'Noisy',", finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void BinaryOperator()
    {
        var finding = Assert.Single(fixture.NoisyTriggeredBy(PurityFragments.NoisyTrigger.BinaryOperator));

        Assert.Equal(CallsImpure, finding.Number.Value);
        Assert.Contains($"{"call operator +"}, which runs the static initializers of 'Noisy',", finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ImplicitConversion()
    {
        var finding = Assert.Single(fixture.NoisyTriggeredBy(PurityFragments.NoisyTrigger.ImplicitConversion));

        Assert.Equal(CallsImpure, finding.Number.Value);
        Assert.Contains($"{"call the conversion to 'int'"}, which runs the static initializers of 'Noisy',", finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void EnumLookupCast()
    {
        var finding = Assert.Single(fixture.NoisyEnumLookedUp());

        Assert.Equal(CallsImpure, finding.Number.Value);
        Assert.Contains($"{"convert to 'Noisy'"}, which runs the static initializers of 'Noisy',", finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ARefusedConstructorOfANestedPackIsNamedAsTheProgramWritesIt()
    {
        var finding = Assert.Single(new PurityFragments().ImpureNestedPackAllocation());

        Assert.Equal(CallsImpure, finding.Number.Value);
        Assert.Contains("call the constructor of 'Bag<Bag<int>>' from pure method", finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ARefusedStaticInitializerNamesTheCompoundAssignmentOperatorAtItsCallSite()
    {
        var finding = Assert.Single(new PurityFragments().CompoundAssignmentWithStaticInitializer(impureInitializer: true));

        Assert.Equal(CallsImpure, finding.Number.Value);
        Assert.Equal(38, finding.Position().Start.Column);
        Assert.Contains("call operator +, which runs the static initializers of 'Noisy', from pure method 'Accumulate'", finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ACompoundAssignmentWithAPureOperatorAndStaticInitializerIsAdmitted()
    {
        Assert.Empty(new PurityFragments().CompoundAssignmentWithStaticInitializer(impureInitializer: false));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void NamedTupleOfAnIntAndAString()
    {
        Assert.True(PurityJudge.FormatsByType(fixture.NamedPair(fixture.Text)));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void NamedTupleOfAnIntAndAClrType()
    {
        var clr = HandBuiltModel.Class("Lazy");

        Assert.False(PurityJudge.FormatsByType(fixture.NamedPair(clr)));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AliasOfAnEnum()
    {
        var suit = new EnumType("Suit", "Probe", new Scope(null), null, null) { UnderlyingType = fixture.Integer };

        Assert.True(PurityJudge.FormatsByType(new TypeAlias("Hand", "Probe", new Scope(null), null, new TypeAliasDeclarationNode()) { AliasedType = suit }));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AliasOfAClrType()
    {
        var clr = HandBuiltModel.Class("Lazy");

        Assert.False(PurityJudge.FormatsByType(new TypeAlias("Later", "Probe", new Scope(null), null, new TypeAliasDeclarationNode()) { AliasedType = clr }));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void Enum()
    {
        var suit = new EnumType("Suit", "Probe", new Scope(null), null, null) { UnderlyingType = fixture.Integer };

        Assert.True(PurityJudge.FormatsByType(suit));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void Newtype()
    {
        Assert.True(PurityJudge.FormatsByType(new Newtype("Meters", "Probe", new Scope(null), null, new NewtypeDeclarationNode())));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void FunctionType()
    {
        Assert.True(PurityJudge.FormatsByType(fixture.Function(pure: false, fixture.Integer, fixture.Integer)));
    }
}