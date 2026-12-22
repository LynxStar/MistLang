using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Facts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

/// <summary>
/// A test passes only where each slot's value lies inside that slot's refinement (runtime-dependent-values
/// Requirement 9.2), so a closing whose argument carries an array length the erased test cannot read is
/// named for refusal, unless the subject's static type has already fixed that argument.
/// </summary>
[Trait("Tier", "1")]
public sealed class ErasedArgumentsTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly AbstractType sequence = new("Sequence<>", "Probe", new(null), null, null);
    private readonly StructType list = HandBuiltModel.Struct("List<>");
    private readonly StructType tagged = HandBuiltModel.Struct("Tagged<,>");

    public ErasedArgumentsTests()
    {
        _ = DeclarationFragments.Parameter(sequence, sequence.Scope, "T");
        var element = DeclarationFragments.Parameter(list, list.Scope, "T");
        var held = DeclarationFragments.Parameter(tagged, tagged.Scope, "T");
        _ = DeclarationFragments.Parameter(tagged, tagged.Scope, "Tag");
        list.BaseAbstractTypes.Add(slots.Closed(sequence, element));
        tagged.BaseAbstractTypes.Add(slots.Closed(sequence, held));
    }

    [Fact]
    public void AnArgumentWithALengthIsNamedForRefusalHoweverDeepItSits()
    {
        var four = slots.ArrayOf(slots.Literal(4));
        var captured = slots.ArrayOf(slots.Capture(new LocalVariable("m", slots.Int)).Value);
        var dependent = slots.ArrayOf(slots.Dependent("N"));

        foreach(var argument in new IMistType[]
            { four, captured, dependent, ListOf(four), new TupleType([four, slots.Int]), new UnionType([four, SizedSequenceTypes.VoidType]) })
        {
            var closing = ListOf(argument);

            Assert.Same(closing, ErasedArguments.Unstated(closing, subject: null));
            Assert.Same(closing, ErasedArguments.Unstated(closing, UnknownType.Instance));
        }
    }

    [Fact]
    public void AClosingInsideATupleASequenceOrAnOptionalIsNamedItself()
    {
        var closing = ListOf(slots.ArrayOf(slots.Literal(4)));

        Assert.Same(closing, ErasedArguments.Unstated(new TupleType([slots.Int, closing]), subject: null));
        Assert.Same(closing, ErasedArguments.Unstated(slots.Closed(slots.Array, closing, slots.Literal(2)), subject: null));
        Assert.Same(closing, ErasedArguments.Unstated(new UnionType([closing, SizedSequenceTypes.VoidType]), subject: null));
    }

    [Fact]
    public void AnArgumentWithNoStatedLengthIsLeftToTheErasedTest()
    {
        Assert.Null(ErasedArguments.Unstated(ListOf(slots.Int), subject: null));
        Assert.Null(ErasedArguments.Unstated(ListOf(slots.ArrayOf(new UnknownValueType(slots.Int))), subject: null));
        Assert.Null(ErasedArguments.Unstated(slots.ArrayOf(slots.Literal(4)), subject: null));
    }

    [Fact]
    public void ASubjectWhoseTypeFixesTheArgumentLeavesNothingUnstated()
    {
        var four = slots.ArrayOf(slots.Literal(4));
        var closing = ListOf(four);
        var wider = slots.Closed(sequence, four);

        foreach(var subject in new IMistType[]
            { closing, wider, new UnionType([wider, SizedSequenceTypes.VoidType]), new UnionType([wider, closing, slots.Closed(sequence, slots.Int)]) })
        {
            Assert.Null(ErasedArguments.Unstated(closing, subject));
        }

        Assert.Null(ErasedArguments.Unstated(new TupleType([closing, slots.Int]), new TupleType([wider, slots.Int])));
    }

    [Fact]
    public void ASubjectThatFixesAnotherLengthOrAnotherArgumentLeavesTheTestUnstated()
    {
        var four = slots.ArrayOf(slots.Literal(4));
        var unsized = slots.ArrayOf(new UnknownValueType(slots.Int));
        var closing = ListOf(four);
        var labelled = slots.Closed(tagged, four, four);

        Assert.Same(closing, ErasedArguments.Unstated(closing, slots.Closed(sequence, unsized)));
        Assert.Same(labelled, ErasedArguments.Unstated(labelled, slots.Closed(sequence, four)));
        Assert.Null(ErasedArguments.Unstated(slots.Closed(tagged, four, slots.Int), slots.Closed(sequence, four)));
    }

    [Fact]
    public void AUnionLeavesTheTestUnstatedWhereAnyConstituentThatCouldPassDoesNotFixTheLength()
    {
        var four = slots.ArrayOf(slots.Literal(4));
        var unsized = slots.ArrayOf(new UnknownValueType(slots.Int));
        var closing = ListOf(four);

        foreach(var subject in new IMistType[]
            {
                new UnionType([slots.Closed(sequence, four), ListOf(unsized)]),
                new UnionType([slots.Closed(sequence, unsized), closing]),
                new UnionType([closing, ListOf(slots.ArrayOf(slots.Literal(5)))]),
                new UnionType([closing, UnknownType.Instance]),
            })
        {
            Assert.Same(closing, ErasedArguments.Unstated(closing, subject));
        }
    }

    [Fact]
    public void ASubjectThatDescendsFromTheTestedClosingFixesItsArgument()
    {
        var four = slots.ArrayOf(slots.Literal(4));
        var tested = slots.Closed(sequence, four);
        var fixedList = HandBuiltModel.Struct("Fixed");
        fixedList.BaseAbstractTypes.Add(tested);

        Assert.Null(ErasedArguments.Unstated(tested, ListOf(four)));
        Assert.Null(ErasedArguments.Unstated(tested, fixedList));
        Assert.Null(ErasedArguments.Unstated(tested, new UnionType([fixedList, tested])));
        Assert.Same(tested, ErasedArguments.Unstated(tested, ListOf(slots.ArrayOf(slots.Literal(5)))));
    }

    [Theory]
    [InlineData(4L, true)]
    [InlineData(5L, false)]
    public void AnUnrelatedConstituentCountsOnlyWhereADeclaredTypeOfAnotherLengthDescendsFromBoth(long length, bool isSettled)
    {
        var marker = new AbstractType("Marker", "Probe", new(null), null, null);
        var tested = slots.Closed(sequence, slots.ArrayOf(slots.Literal(4)));
        var both = HandBuiltModel.Struct("Both");
        both.BaseAbstractTypes.Add(marker);
        both.BaseAbstractTypes.Add(slots.Closed(sequence, slots.ArrayOf(slots.Literal(length))));
        var subject = new UnionType([marker, tested]);

        Assert.Null(ErasedArguments.Unstated(tested, subject));

        using(ErasedArguments.Enter([both]))
        {
            Assert.Equal(isSettled, ErasedArguments.Unstated(tested, subject) is null);
        }
    }

    [Fact]
    public void ARunTimeLengthIsUnstatedOnlyWhereItsRefinementAdmitsLessThanTheSubjectMayHold()
    {
        var narrow = slots.Capture(new LocalVariable("narrow", slots.Int));
        var wide = slots.Capture(new LocalVariable("wide", slots.Int));
        var every = slots.Capture(new LocalVariable("every", slots.Int));
        var refinements = new SlotRefinements();
        refinements.Keep(narrow, new IntegralSet([new IntegralInterval(5, 6)]));
        refinements.Keep(wide, new IntegralSet([new IntegralInterval(4, 9)]));
        refinements.Keep(every, new IntegralSet([new IntegralInterval(0, null)]));
        using var predicates = SlotPredicates.Enter(refinements);
        var (some, more, all) = (ListOf(slots.ArrayOf(narrow.Value)), ListOf(slots.ArrayOf(wide.Value)), ListOf(slots.ArrayOf(every.Value)));

        Assert.Null(ErasedArguments.Unstated(all, subject: null));
        Assert.Null(ErasedArguments.Unstated(more, some));
        Assert.Null(ErasedArguments.Unstated(more, ListOf(slots.ArrayOf(slots.Literal(4)))));
        Assert.Same(some, ErasedArguments.Unstated(some, more));
        Assert.Same(some, ErasedArguments.Unstated(some, all));
    }

    private ConstructedType ListOf(IMistType element)
    {
        return slots.Closed(list, element);
    }
}