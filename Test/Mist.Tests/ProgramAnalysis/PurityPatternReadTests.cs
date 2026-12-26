// What a pure scope reads through a pattern, a counted slice and an index, and what each refusal names
// (specs/purity/requirements.md Requirements 7, 8.1 and 10; the judge table in specs/purity/design.md).

using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

public sealed class PurityPatternReadTests
{
    private const string ReadsMutable = "MIST0138";
    private const string CallsImpure = "MIST0139";

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("counted-list-pattern-slices-through-an-impure-slice-method", "call 'Slice'")]
    [InlineData("counted-list-pattern-slices-through-an-impure-range-indexer", "read 'this[]'")]
    public void ACountedListPatternJudgesItsSliceAgainstTheScrutinee(string fragment, string named)
    {
        Refused(fragment, CallsImpure, named);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ACountedListPatternWhoseMembersArePureIsAdmitted()
    {
        Assert.Empty(new PurityFragments().PatternReads("counted-list-pattern-slices-through-pure-members"));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ACountRefusedForTheListPatternIsNotRefusedAgainForItsSlice()
    {
        Refused("counted-list-pattern-with-an-impure-count-slices-through-an-impure-slice-method", CallsImpure, "read 'Count'");
    }

    [Fact]
    [Trait("Tier", "2")]
    public void EveryOperandOfADisjunctionIsJudged()
    {
        Refused("disjunction-reads-a-mutable-field-in-its-second-operand", ReadsMutable, "field 'Level'");
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ASubpatternWhoseMemberTheBinderRefusedReadsNothing()
    {
        Assert.Empty(new PurityFragments().PatternReads("property-pattern-names-a-static-field-the-binder-refused"));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("struct", "static", false)]
    [InlineData("tuple", "static", false)]
    [InlineData("struct", "this", false)]
    [InlineData("tuple", "this", false)]
    [InlineData("struct", "parameter", false)]
    [InlineData("tuple", "parameter", false)]
    [InlineData("struct", "static", true)]
    [InlineData("tuple", "static", true)]
    [InlineData("struct-in-struct", "static", false)]
    [InlineData("tuple-in-struct", "static", false)]
    [InlineData("struct-in-tuple", "static", false)]
    [InlineData("tuple-in-tuple", "static", true)]
    [InlineData("struct-at-a-position", "static", false)]
    [InlineData("tuple-at-a-position", "static", true)]
    [InlineData("optional-struct", "static", false)]
    [InlineData("optional-struct", "this", true)]
    [InlineData("optional-tuple", "static", false)]
    [InlineData("optional-struct-tested-by-type", "parameter", false)]
    [InlineData("optional-struct-in-struct", "static", false)]
    [InlineData("optional-struct-at-a-position", "static", false)]
    public void APropertyPatternOverAValueInAReadonlyFieldIsAdmitted(string shape, string heldIn, bool switched)
    {
        Assert.Empty(new PurityFragments().StoredPatternRead(shape, heldIn, isReadonly: true, switched));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("struct", "static", false, "field 'K'")]
    [InlineData("tuple", "static", false, "field 'K'")]
    [InlineData("struct-in-struct", "this", false, "field 'K'")]
    [InlineData("struct-at-a-position", "parameter", false, "field 'K'")]
    [InlineData("optional-struct", "static", false, "field 'K'")]
    [InlineData("optional-struct-tested-by-type", "static", false, "field 'K'")]
    [InlineData("optional-object", "static", true, "field 'N'")]
    [InlineData("struct-in-union", "static", true, "the 'Point' boxed in 'K'")]
    [InlineData("struct-in-optional-union", "static", true, "the 'Point' boxed in 'K'")]
    [InlineData("object", "static", true, "field 'N'")]
    [InlineData("object", "this", true, "field 'N'")]
    [InlineData("object-in-struct", "static", true, "field 'N'")]
    [InlineData("object-in-tuple", "static", true, "field 'N'")]
    [InlineData("object-at-a-position", "static", true, "field 'N'")]
    [InlineData("struct-in-object", "static", true, "field 'Held'")]
    public void APropertyPatternThatReachesAnUnstableFieldIsRefusedOnceAtThatField(string shape, string heldIn, bool isReadonly, string named)
    {
        var finding = Assert.Single(new PurityFragments().StoredPatternRead(shape, heldIn, isReadonly));

        Assert.Equal(ReadsMutable, finding.Number.Value);
        Assert.Contains($"Cannot read {named}", finding.Message, StringComparison.Ordinal);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("struct", false)]
    [InlineData("struct", true)]
    [InlineData("struct-in-struct", false)]
    [InlineData("struct-in-struct", true)]
    public void AStructAPatternBindsFromAReadonlyFieldIsTheScopesOwnCopy(string shape, bool switched)
    {
        Assert.Empty(new PurityFragments().BoundRead(shape, isReadonly: true, switched));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("struct", false, "field 'K'")]
    [InlineData("struct-in-struct", false, "field 'K'")]
    [InlineData("object", true, "field 'N'")]
    public void ABindingIsRefusedOnceWhereItsMatchOrItsObjectReadsAnUnstableField(string shape, bool isReadonly, string named)
    {
        var finding = Assert.Single(new PurityFragments().BoundRead(shape, isReadonly));

        Assert.Equal(ReadsMutable, finding.Number.Value);
        Assert.Contains($"Cannot read {named}", finding.Message, StringComparison.Ordinal);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("pure-getter-reads-the-backing-field-of-a-get-only-property", null)]
    [InlineData("pure-getter-reads-the-backing-field-of-an-init-only-property", null)]
    [InlineData("pure-getter-reads-the-backing-field-of-a-settable-property", ReadsMutable)]
    public void TheBackingFieldOfAPropertyWithNoSetterOrAnInitIsStable(string fragment, string? expected)
    {
        var findings = new PurityFragments().PatternReads(fragment);

        Assert.Equal(expected, Assert.Single(findings.DefaultIfEmpty())?.Number.Value);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AnElementOfAReadonlyValueHeldInAStableFieldIsAdmitted()
    {
        Assert.Empty(new PurityFragments().PatternReads("pure-method-indexes-a-readonly-value-held-in-a-stable-field"));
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
    [InlineData("mutable-field", ReadsMutable, "read field 'Inner'", 12)]
    [InlineData("impure-getter", CallsImpure, "read 'Inner'", 12)]
    [InlineData("readonly-field", ReadsMutable, "read an element of 'w.Inner.Buf'", 38)]
    public void ASpanElementReadPreservesARefusalInItsReceiverChain(string innerMember, string number, string operation, int column)
    {
        var finding = Assert.Single(new PurityFragments().NestedSpanFieldRead(innerMember));

        Assert.Equal(number, finding.Number.Value);
        Assert.Contains($"Cannot {operation}", finding.Message, StringComparison.Ordinal);
        Assert.Equal("hand-built.mist", finding.Location.Path);
        Assert.Equal(column, finding.Position().Start.Column);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("allocation", "call the constructor of 'Noisy'")]
    [InlineData("bare-static-field", "read 'Seed'")]
    [InlineData("bare-static-property", "read 'Level'")]
    [InlineData("unary-operator", "call operator -")]
    [InlineData("explicit-conversion", "call the conversion to 'int'")]
    [InlineData("binary-operator", "call operator +")]
    [InlineData("implicit-conversion", "call the conversion to 'int'")]
    [InlineData("enum-lookup-cast", "convert to 'Noisy'")]
    public void ARefusedStaticInitializerNamesTheOperationThatRunsIt(string trigger, string operation)
    {
        var finding = Assert.Single(new PurityFragments().NoisyTriggers(trigger));

        Assert.Equal(CallsImpure, finding.Number.Value);
        Assert.Contains($"{operation}, which runs the static initializers of 'Noisy',", finding.Message, StringComparison.Ordinal);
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

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("named-tuple-of-an-int-and-a-string", true)]
    [InlineData("named-tuple-of-an-int-and-a-clr-type", false)]
    [InlineData("alias-of-an-enum", true)]
    [InlineData("alias-of-a-clr-type", false)]
    [InlineData("enum", true)]
    [InlineData("newtype", true)]
    [InlineData("function-type", true)]
    public void ATypeFormatsByTypeWhenWhatItHoldsDoes(string shape, bool expected)
    {
        Assert.Equal(expected, new PurityFragments().FormatsByType(shape));
    }

    private static void Refused(string fragment, string expected, string named)
    {
        var finding = Assert.Single(new PurityFragments().PatternReads(fragment));

        Assert.True(finding.Number.Value == expected, $"{fragment}: expected {expected}, got {finding.Number.Value}: {finding.Message}");
        Assert.Contains(named, finding.Message, StringComparison.Ordinal);
    }
}