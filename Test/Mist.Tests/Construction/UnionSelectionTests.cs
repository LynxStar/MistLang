using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.Construction;

public sealed class UnionSelectionTests
{
    private readonly HandBuiltRefinements h = new();

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(true)]
    [InlineData(false)]
    public void ASharedSpellingRequiresAUniqueIdentityAmongFreeMembers(bool identical)
    {
        var first = Tuple(h.Int, h.String);
        var second = Tuple(h.Int, h.Int);
        var source = identical ? second : Tuple(h.String, h.Int);
        var target = new UnionType([first, second, Tuple(h.Int, h.Int, h.Int), h.Int]);
        var entries = target.Constituents.Select(type => new UnionEntry(type, type, EntryOutcome.RuledOut, [])).ToArray();

        var outcomes = UnionSelection.Bind(source, target, entries, new StubUnionFacts { HasRepresentation = true });

        Assert.Equal([EntryOutcome.RuledOut, identical ? EntryOutcome.Selected : EntryOutcome.RuledOut,
            EntryOutcome.RuledOut, EntryOutcome.RuledOut], outcomes);
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(true)]
    [InlineData(false)]
    public void ARecordedLiteralEntryAppliesOnlyToItsOwnSourceEvenWithoutRepresentation(bool original)
    {
        var pair = Tuple(h.Int, h.Int);
        var target = new UnionType([h.String, pair]);
        var facts = new StubUnionFacts
        {
            Literal = true,
            WrittenType = pair,
            WrittenTarget = target,
            WrittenMember = pair,
        };
        var source = original ? pair : Tuple(h.Int, h.Int);
        var entries = target.Constituents.Select(type => new UnionEntry(type, type, EntryOutcome.RuledOut, [])).ToArray();

        var outcomes = UnionSelection.Bind(source, target, entries, facts);

        Assert.Equal(original ? [EntryOutcome.RuledOut, EntryOutcome.Selected] : [EntryOutcome.Possible, EntryOutcome.Possible], outcomes);
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(false, false, false)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    public void OnlyBaseRivalsIncludeAFitWithAnUnmetProofAndRepresentationCanResolveThem(bool byBase, bool resolved, bool ambiguous)
    {
        var left = Tuple(h.String, h.Int);
        var right = Tuple(h.Int, h.String);
        var owed = new TupleSlot(h.Literal(1), h.String, false, true);
        var first = new UnionEntry(left, left, EntryOutcome.Selected, []);
        var second = new UnionEntry(right, right, EntryOutcome.RuledOut, [owed]);
        var fit = new TupleChoice(second, [owed]);
        var selection = new TupleSelection(new IdentityOnly());

        var rivals = selection.Rivals([first, second], [fit], byBase, _ => false, members =>
        {
            Assert.True(byBase);
            Assert.Equal([left, right], members);
            return resolved;
        });

        Assert.Equal(ambiguous ? [left, right] : Array.Empty<IMistType>(), rivals);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(true)]
    [InlineData(false)]
    public void ARefinedNestedSlotKeepsTheWrittenElementAndItsOwnProof(bool satisfied)
    {
        var small = HandBuiltModel.Refined(h.Int, "Small");
        var element = HandBuiltRefinements.Local(h.Int);
        var inner = new TupleLiteralExpression(HandBuiltModel.Node(), [h.Literal(0), element], [null, null], Tuple(h.Int, h.Int));
        var value = new TupleLiteralExpression(HandBuiltModel.Node(), [inner, h.Literal(2)], [null, null], Tuple(inner.Type, h.Int));
        var member = Tuple(Tuple(h.Int, small), h.Int);
        var target = new UnionType([member, h.String]);

        var choices = TupleChoices.Bind(null, value, target, target, (written, slot) =>
            ReferenceEquals(written, element) && ReferenceEquals(slot, small) && satisfied);

        var choice = Assert.Single(choices.Fits);
        Assert.Same(choice, choices.Preferred());
        Assert.Same(member, choices.Settled());
        var proof = Assert.Single(choice.Entry.Slots, slot => ReferenceEquals(slot.Slot, small));
        Assert.Same(element, proof.Element);
        Assert.Equal(satisfied ? [] : new[] { proof }, choice.Required);
    }

    private sealed class StubUnionFacts : IUnionFacts
    {
        public bool HasRepresentation { get; init; }
        public bool Literal { get; init; }
        public IMistType? WrittenType { get; init; }
        public IMistType? WrittenTarget { get; init; }
        public IMistType? WrittenMember { get; init; }

        public IMistType Inner(IMistType entity)
        {
            return entity;
        }

        public bool Same(IMistType left, IMistType right)
        {
            return ReferenceEquals(left, right);
        }

        public bool Free(IMistType origin, IMistType destination)
        {
            return destination is ITupleType { ElementTypes.Count: 2 };
        }

        public bool Identity(IMistType origin, IMistType destination)
        {
            return ReferenceEquals(origin, destination);
        }

        public bool Spelt(IMistType left, IMistType right)
        {
            return left is ITupleType { ElementTypes.Count: 2 } && right is ITupleType { ElementTypes.Count: 2 };
        }

        public bool Proven(IMistType origin, IMistType destination)
        {
            throw new NotSupportedException();
        }

        public bool WrittenProven(IMistType destination)
        {
            throw new NotSupportedException();
        }
    }

    private sealed class IdentityOnly : ITupleRelations
    {
        public IMistType Normalized(IMistType entity)
        {
            return entity;
        }

        public bool Reaches(IMistType origin, IMistType destination)
        {
            return ReferenceEquals(origin, destination);
        }
    }
}