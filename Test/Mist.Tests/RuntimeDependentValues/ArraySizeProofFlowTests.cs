using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.RuntimeDependentValues;

/// <summary>
/// A <c>uint</c>, <c>long</c> or <c>ulong</c> size, which the length's domain does not widen from, judged against the
/// length's contract inside the domain's range through the refinement analyzer over hand-built bodies: a creation's
/// or a <c>stackalloc</c>'s size and an <c>int[m]</c> written in a declaration, refused where nothing proves it and
/// admitted under a guard.
/// </summary>
[Trait("Tier", "2")]
public sealed class ArraySizeProofFlowTests
{
    private readonly HandBuiltSlots slots = new();

    public ArraySizeProofFlowTests()
    {
        slots.Array.TypeParametersList[1].Domain = slots.ZeroOrPositive;
    }

    private IReadOnlyList<Diagnostic> Analyze(params Statement[] statements)
    {
        return slots.Refinements.Built.Analyze(new RefinementAnalyzer(), HandBuiltModel.Block(statements));
    }

    private LocalDeclarationStatement Created(LocalVariable size)
    {
        var creation = slots.Create(slots.Capture(size));
        return new LocalDeclarationStatement(new LocalVariable("a", creation.Type), creation);
    }

    private LocalDeclarationStatement Written(LocalVariable size)
    {
        var written = slots.Capture(size);
        var creation = slots.Create(slots.Capture(size));
        return HandBuiltSlots.Declare(new LocalVariable("x", slots.ArrayOf(written.Value)), creation, written);
    }

    private LocalDeclarationStatement Allocated(string sequence, LocalVariable size)
    {
        var definition = (ClassType)((ConstructedType)slots.Refinements.Sequence(sequence)).Definition;
        definition.TypeParametersList[1].Domain = slots.ZeroOrPositive;
        var length = slots.Capture(size);
        var allocation = new StackallocExpression(HandBuiltModel.Node(), slots.Int, length.Initializer, slots.Closed(definition, slots.Int, length.Value))
        {
            Captures = [length],
        };
        return new LocalDeclarationStatement(new LocalVariable("s", allocation.Type), allocation);
    }

    private IfStatement Between(LocalVariable size, long low, long high, Statement guarded)
    {
        var value = HandBuiltRefinements.Read(size);
        return HandBuiltRefinements.If(
            slots.Refinements.And(
                slots.Refinements.Binary(value, BinaryOperatorKind.GreaterThanOrEqual, slots.Refinements.Literal(low)),
                slots.Refinements.Binary(HandBuiltRefinements.Read(size), BinaryOperatorKind.LessThanOrEqual, slots.Refinements.Literal(high))),
            guarded);
    }

    private LocalVariable Size(string type)
    {
        return new LocalVariable("n", slots.Refinements.Built.Type(type));
    }

    [Theory]
    [InlineData("Int32")]
    [InlineData("Int64")]
    public void AnArrayCreationReportsTheNullableSize(string type)
    {
        var refused = Assert.Single(Analyze(Created(NullableSize(type))));

        Assert.Equal("MIST0280", refused.Number.Value);
        Assert.Contains("argument 'n' of type '", refused.Message, StringComparison.Ordinal);
        Assert.Contains("parameter 'Length' of type 'ZeroOrPositiveInt'", refused.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Span", "Int32")]
    [InlineData("ReadOnlySpan", "Int64")]
    public void AStackAllocationReportsTheNullableSize(string sequence, string type)
    {
        var refused = Assert.Single(Analyze(Allocated(sequence, NullableSize(type))));

        Assert.Equal("MIST0280", refused.Number.Value);
    }

    private LocalVariable NullableSize(string type)
    {
        var built = slots.Refinements.Built;
        return new LocalVariable("n", new UnionType([built.Type(type), built.Type("Void")]));
    }

    [Theory]
    [InlineData("Int64", "(fails when n <= -1)")]
    [InlineData("UInt32", "(fails when n >= 2147483648)")]
    [InlineData("UInt64", "(fails when n >= 2147483648)")]
    public void ACreationSizedByAnUnprovenWideValueIsRefusedAsAnIntSizeIs(string type, string failing)
    {
        var refused = Assert.Single(Analyze(Created(Size(type))));

        Assert.Equal("MIST0272", refused.Number.Value);
        Assert.Contains("to 'ZeroOrPositiveInt' without proving its refinement '>= 0 and <= 2147483647' " + failing, refused.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Int64")]
    [InlineData("UInt32")]
    [InlineData("UInt64")]
    public void ACreationSizedByAWideValueAGuardBoundsIsAdmitted(string type)
    {
        var size = Size(type);

        Assert.Empty(Analyze(Between(size, 0, 100, Created(size))));
    }

    [Fact]
    public void ALongProvenOnlyNonNegativeIsRefusedAboveTheDomainsRange()
    {
        var size = Size("Int64");
        var guarded = HandBuiltRefinements.If(
            slots.Refinements.Binary(HandBuiltRefinements.Read(size), BinaryOperatorKind.GreaterThanOrEqual, slots.Refinements.Literal(0L)), Created(size));

        var refused = Assert.Single(Analyze(guarded));

        Assert.Equal("MIST0272", refused.Number.Value);
        Assert.Contains("(fails when n >= 2147483648)", refused.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Span", "Int64", "(fails when n <= -1)")]
    [InlineData("Span", "UInt32", "(fails when n >= 2147483648)")]
    [InlineData("ReadOnlySpan", "UInt64", "(fails when n >= 2147483648)")]
    public void AStackallocSizedByAnUnprovenWideValueIsRefusedAsAnIntSizeIs(string sequence, string type, string failing)
    {
        var refused = Assert.Single(Analyze(Allocated(sequence, Size(type))));

        Assert.Equal("MIST0272", refused.Number.Value);
        Assert.Contains("to 'ZeroOrPositiveInt' without proving its refinement '>= 0 and <= 2147483647' " + failing, refused.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Span", "Int64")]
    [InlineData("Span", "UInt64")]
    [InlineData("ReadOnlySpan", "UInt32")]
    public void AStackallocSizedByAWideValueAGuardBoundsIsAdmitted(string sequence, string type)
    {
        var size = Size(type);

        Assert.Empty(Analyze(Between(size, 0, 100, Allocated(sequence, size))));
    }

    [Fact]
    public void AWrittenLengthSizedByALongIsJudgedByValueAtTheTypeAndTheCreation()
    {
        var size = Size("Int64");

        Assert.Equal(["MIST0272", "MIST0272"], Analyze(Written(size)).Select(diagnostic => diagnostic.Number.Value));
        Assert.Empty(Analyze(Between(size, 0, 100, Written(size))));
    }
}