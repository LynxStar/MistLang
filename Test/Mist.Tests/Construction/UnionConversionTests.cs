using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Construction;

[Trait("Tier", "1")]
public sealed class UnionConversionTests
{
    private readonly AbstractType poke = new("IPoke", "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>());
    private readonly ClassType motor = OwnedSlotFragments.Class("Motor", new MemberModifiers { IsOwned = true });
    private readonly ClassType top = new("Object", "System", new Scope(null), null, null);
    private readonly StructType integer = new("Int32", "Standard", new Scope(null), null, null);
    private readonly ClassType text = new("String", "Standard", new Scope(null), null, null);

    public UnionConversionTests()
    {
        motor.BaseAbstractTypes.Add(poke);
    }

    [Theory]
    [InlineData("the wide member, then the narrow one", "the narrow member", true)]
    [InlineData("the wide member, then the narrow one", "the wide member", false)]
    [InlineData("the narrow member, then the wide one", "the narrow member", true)]
    [InlineData("the narrow member, then the wide one", "the wide member", false)]
    [InlineData("two members neither of which converts to the other", "the narrow member", null)]
    [InlineData("two members neither of which converts to the other", "the unrelated member", null)]
    public void NarrowestWinsInEitherOrderButIncomparableMembersRemainPossible(string members, string named, bool? selected)
    {
        var loud = new AbstractType("ILoud", "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>());
        var side = new AbstractType("ISide", "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>());
        var siren = OwnedSlotFragments.Class("Siren", new MemberModifiers { IsOwned = true });
        loud.BaseAbstractTypes.Add(poke);
        siren.BaseAbstractTypes.AddRange([loud, side]);
        var wide = OwnedSlotFragments.Tuple(poke, integer);
        var narrow = OwnedSlotFragments.Tuple(loud, integer);
        var unrelated = OwnedSlotFragments.Tuple(side, integer);
        var union = new UnionType(members switch
        {
            "the wide member, then the narrow one" => [wide, narrow, text],
            "the narrow member, then the wide one" => [narrow, wide, text],
            _ => [narrow, unrelated, text],
        });
        var name = named switch { "the narrow member" => narrow, "the wide member" => wide, _ => unrelated };
        var source = OwnedSlotFragments.Tuple(siren, integer);
        var evidence = new Evidence([(source, narrow), (source, wide), (source, unrelated), (narrow, wide)]);
        var conversion = UnionConversion.Bind(evidence, Local(source), union);

        var expected = selected switch { true => EntryOutcome.Selected, false => EntryOutcome.RuledOut, null => EntryOutcome.Possible };
        Assert.Equal(expected, Entry(conversion, name));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AlikeMembersLeaveTheDistinctWiderChoiceOrTheSoleFreeMember(bool hasWider)
    {
        var wide = OwnedSlotFragments.Tuple(top, integer);
        var plain = OwnedSlotFragments.Tuple(poke, integer);
        var refined = OwnedSlotFragments.Tuple(poke, HandBuiltModel.Refined(integer, "Small"));
        var source = OwnedSlotFragments.Tuple(motor, integer);
        var union = new UnionType(hasWider ? [wide, plain, refined] : [plain, refined]);
        var evidence = new Evidence([(source, wide)], alike: (plain, refined));

        var conversion = UnionConversion.Bind(evidence, Local(source), union);

        Assert.Equal(EntryOutcome.Selected, Entry(conversion, hasWider ? wide : plain));
        Assert.Equal(EntryOutcome.RuledOut, Entry(conversion, refined));
    }

    [Theory]
    [InlineData("bound to a member its constant is narrowed for", "that member", true)]
    [InlineData("bound to a member its constant is narrowed for", "the wide member", false)]
    [InlineData("bound to no member", "the member its constant fits", true)]
    [InlineData("bound to no member", "the wide member", false)]
    [InlineData("bound to no member, with a constant too large", "the member its constant fits", false)]
    [InlineData("bound to no member, with a constant too large", "the wide member", true)]
    public void AWrittenTupleIsInTheMemberItWasBoundToOrElseTheOneItsElementsSelect(string written, string named, bool selected)
    {
        var (union, narrow, wide) = Members();
        var name = named == "the wide member" ? wide : narrow;
        var tooLarge = written.EndsWith("too large", StringComparison.Ordinal);
        var bound = written.StartsWith("bound to a member", StringComparison.Ordinal);
        var literal = Written(tooLarge ? 300 : 1, bound ? (union, narrow) : null);
        var evidence = new Evidence([(narrow, wide)], written: bound || tooLarge ? [wide] : [narrow, wide]);

        Assert.Equal(selected ? EntryOutcome.Selected : EntryOutcome.RuledOut, Entry(UnionConversion.Bind(evidence, literal, union), name));
    }

    [Fact]
    public void IdenticallyRepresentedMembersKeepDistinctTags()
    {
        var plain = OwnedSlotFragments.Tuple(poke, integer);
        var refined = OwnedSlotFragments.Tuple(poke, HandBuiltModel.Refined(integer, "Small"));
        var target = new UnionType([plain, refined]);

        var representation = new Evidence([], alike: (plain, refined));
        Assert.True(ConvertedValue.Apart(representation, target, plain, refined));
        Assert.False(ConvertedValue.Apart(representation, target, plain, plain));
    }

    [Fact]
    public void ARefinedWinnerAndThePlainAlternativeKeepTheirOwnProofObligations()
    {
        var small = HandBuiltModel.Refined(integer, "Small");
        var narrow = OwnedSlotFragments.Tuple(poke, small);
        var wide = OwnedSlotFragments.Tuple(poke, new StructType("Int64", "Standard", new Scope(null), null, null));
        var target = new UnionType([narrow, wide]);
        var tuple = Local(OwnedSlotFragments.Tuple(motor, integer));

        var evidence = new Evidence([(tuple.Type, narrow), (tuple.Type, wide), (narrow, wide)]);
        var choices = TupleChoices.Bind(evidence, tuple, target, target, (_, _) => false);

        Assert.Equal(EntryOutcome.Selected, Entry(choices.Conversion, narrow));
        var winner = Assert.Single(choices.Fits, choice => choice.Entry.Outcome == EntryOutcome.Selected);
        Assert.Same(small, Assert.Single(winner.Required).Slot);
        Assert.Same(wide, choices.Settled());
    }

    [Fact]
    public void WithoutRepresentationEvidenceAProofRetainsEveryUnboundCandidate()
    {
        var first = OwnedSlotFragments.Tuple(poke, integer);
        var second = OwnedSlotFragments.Tuple(top, integer);
        var target = new UnionType([first, second]);

        var conversion = UnionConversion.Bind(null, Local(OwnedSlotFragments.Tuple(motor, integer)), target);

        Assert.Equal(EntryOutcome.Possible, Entry(conversion, first));
        Assert.Equal(EntryOutcome.Possible, Entry(conversion, second));
    }

    [Fact]
    public void APossibleNarrowerMemberDoesNotCompeteWithAProvenWiderMember()
    {
        var (union, narrow, wide) = Members();
        var source = OwnedSlotFragments.Tuple(motor, integer);
        var evidence = new Evidence([(source, wide), (narrow, wide)], possible: (source, narrow));
        var conversion = UnionConversion.Bind(evidence, Local(source), union);

        Assert.Equal(EntryOutcome.RuledOut, Entry(conversion, narrow));
        Assert.Equal(EntryOutcome.Selected, Entry(conversion, wide));
    }

    [Fact]
    public void AnUncertainConversionIsRuledOutEvenWithoutARival()
    {
        var index = new StructType("Index", "Standard", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>())
        {
            Modifiers = DeclarationFragments.Public with { IsIntrinsic = true },
        };
        var candidate = OwnedSlotFragments.Tuple(poke, index);
        var source = OwnedSlotFragments.Tuple(motor, integer);
        var conversion = UnionConversion.Bind(new Evidence([], possible: (source, candidate)), Local(source), new UnionType([candidate, text]));

        Assert.Equal(EntryOutcome.RuledOut, Entry(conversion, candidate));
    }

    private static EntryOutcome Entry(UnionConversion conversion, IMistType member)
    {
        return Assert.Single(conversion.Entries, entry => ReferenceEquals(entry.Constituent, member)).Outcome;
    }

    private static LocalReferenceExpression Local(IMistType type)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("t", type));
    }

    private (UnionType Union, TupleType Narrow, TupleType Wide) Members()
    {
        var narrow = OwnedSlotFragments.Tuple(poke, new StructType("Byte", "Standard", new Scope(null), null, null));
        var wide = OwnedSlotFragments.Tuple(top, new StructType("Int64", "Standard", new Scope(null), null, null));

        return (new UnionType([wide, narrow, text]), narrow, wide);
    }

    private TupleLiteralExpression Written(int constant, (IMistType Target, IMistType Constituent)? entry)
    {
        return new TupleLiteralExpression(
            HandBuiltModel.Node(), [Local(motor), HandBuiltModel.Literal(integer, constant)], [null, null], OwnedSlotFragments.Tuple(motor, integer))
        {
            UnionEntry = entry,
        };
    }

    private sealed class Evidence(
        IReadOnlyList<(IMistType From, IMistType To)> proven,
        (IMistType From, IMistType To)? possible = null,
        (IMistType First, IMistType Second)? alike = null,
        IReadOnlyList<IMistType>? written = null) : IUnionRepresentation
    {
        public bool Spelt(IMistType left, IMistType right)
        {
            return ReferenceEquals(left, right) || alike == (left, right) || alike == (right, left);
        }

        public ConversionEvidence Check(IMistType from, IMistType to)
        {
            return ReferenceEquals(from, to) || proven.Contains((from, to))
                ? ConversionEvidence.Proven(ConversionReason.Assignable)
                : ConversionEvidence.PossibleIf(ConversionReason.Assignable, possible == (from, to));
        }

        public ConversionEvidence Check(Expression value, IMistType slot)
        {
            return written?.Contains(slot) == true ? ConversionEvidence.Proven(ConversionReason.Constant) : ConversionEvidence.Impossible();
        }

        public SuppliedBase Base(ClassType type)
        {
            throw new NotSupportedException();
        }

        public bool Supplies(IMistType held, AbstractType contract)
        {
            throw new NotSupportedException();
        }

        public bool ResolvesAmbiguity(IMistType source, List<IMistType> fits)
        {
            throw new NotSupportedException();
        }

        public bool Rooted(IMistType type)
        {
            throw new NotSupportedException();
        }
    }
}