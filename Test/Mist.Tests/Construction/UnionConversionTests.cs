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
    private readonly IUnionRepresentation representation = HandBuiltModel.CreateModel().TypeInterner.Emitted.Unions;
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
        var conversion = UnionConversion.Bind(representation, Local(OwnedSlotFragments.Tuple(siren, integer)), union);

        var expected = selected switch { true => EntryOutcome.Selected, false => EntryOutcome.RuledOut, null => EntryOutcome.Possible };
        Assert.Equal(expected, Entry(conversion, name));
    }

    [Theory]
    [InlineData("a refined slot beside a wider plain one", "the narrow member", true)]
    [InlineData("a refined slot beside a wider plain one", "the wide member", false)]
    [InlineData("a .NET interface that varies beside System.Object", "the narrow member", true)]
    [InlineData("a .NET interface that varies beside System.Object", "the wide member", false)]
    [InlineData("a .NET interface that does not vary beside System.Object", "the narrow member", false)]
    [InlineData("a .NET interface that does not vary beside System.Object", "the wide member", true)]
    [InlineData("unknown beside a listed abstract type", "the narrow member", true)]
    [InlineData("unknown beside a listed abstract type", "the wide member", false)]
    [InlineData("two members spelled alike beside a wider one", "the narrow member", false)]
    [InlineData("two members spelled alike beside a wider one", "the wide member", true)]
    [InlineData("two members spelled alike", "the narrow member", true)]
    [InlineData("two members spelled alike", "the wide member", false)]
    public void ATupleConvertedToAUnionIsInTheMemberTheEmittedTypesSelect(string members, string named, bool selected)
    {
        var loud = new AbstractType("ILoud", "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>());
        var compared = new AbstractType("IComparable", "System", new Scope(null), null, null);
        compared.TypeParametersList.Add(new TypeParameter("T", 0, compared.Scope, compared) { ClrDeclaresIn = members.Contains("that varies", StringComparison.Ordinal) });
        var siren = OwnedSlotFragments.Class("Siren", new MemberModifiers { IsOwned = true });
        loud.BaseAbstractTypes.Add(poke);
        siren.BaseAbstractTypes.AddRange([loud, new ConstructedType(compared, [top])]);
        var small = new RefinedType(integer, HandBuiltModel.Node(), "Small");
        var texts = new ConstructedType(compared, [text]);
        var plain = OwnedSlotFragments.Tuple(loud, integer);
        var (wide, narrow, others) = members switch
        {
            "a refined slot beside a wider plain one" => (OwnedSlotFragments.Tuple(poke, integer), OwnedSlotFragments.Tuple(loud, small), Array.Empty<IMistType>()),
            "unknown beside a listed abstract type" => (OwnedSlotFragments.Tuple(UnknownType.Instance, integer), plain, []),
            "two members spelled alike beside a wider one" => (OwnedSlotFragments.Tuple(poke, integer), plain, [OwnedSlotFragments.Tuple(loud, small)]),
            "two members spelled alike" => (OwnedSlotFragments.Tuple(loud, small), plain, []),
            _ => (OwnedSlotFragments.Tuple(top, integer), OwnedSlotFragments.Tuple(texts, integer), []),
        };
        var union = new UnionType([wide, narrow, .. others, text]);
        var name = named == "the narrow member" ? narrow : wide;
        var conversion = UnionConversion.Bind(representation, Local(OwnedSlotFragments.Tuple(siren, integer)), union);

        Assert.Equal(selected ? EntryOutcome.Selected : EntryOutcome.RuledOut, Entry(conversion, name));
    }

    [Theory]
    [InlineData("a built-in type", "a .NET interface", true)]
    [InlineData("a built-in type", "a native integer", true)]
    [InlineData("a built-in type", "a Standard struct that is a .NET type", true)]
    [InlineData("a built-in type", "a Standard abstract type that is a .NET type", true)]
    [InlineData("a built-in type", "an abstract type only its Mist declaration lists", true)]
    [InlineData("a built-in type", "a source-declared abstract type", false)]
    [InlineData("a built-in type", "another built-in type", false)]
    [InlineData("a source-declared type that lists a Standard abstract type that is a .NET type", "a .NET interface", true)]
    [InlineData("a source-declared type that lists a Standard abstract type that is a .NET type", "a source-declared abstract type", false)]
    public void SubstitutedBasesCannotRuleOutRuntimeConversions(string element, string slot, bool uncertain)
    {
        var loud = new AbstractType("ILoud", "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>());
        var siren = OwnedSlotFragments.Class("Siren", new MemberModifiers { IsOwned = true });
        loud.BaseAbstractTypes.Add(poke);
        siren.BaseAbstractTypes.Add(loud);
        var clonable = new AbstractType("IClonable", "Standard", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>());
        var sequence = new AbstractType("IEnumerable", "Standard", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>()) { ClrMetadataName = "System.Collections.IEnumerable" };
        var number = new StructType("Int32", "Standard", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>())
        {
            Modifiers = DeclarationFragments.Public with { IsIntrinsic = true, IsOwned = true, IsReadonly = true },
        };
        var bag = OwnedSlotFragments.Class("Bag", new MemberModifiers { IsReadonly = true });
        number.BaseAbstractTypes.Add(clonable);
        bag.BaseAbstractTypes.Add(sequence);
        IMistType held = element == "a built-in type" ? number : bag;
        IMistType taken = slot switch
        {
            "a .NET interface" => new AbstractType("IFormattable", "System", new Scope(null), null, null),
            "a native integer" => new StructType("IntPtr", "System", new Scope(null), null, null),
            "a Standard struct that is a .NET type" => new StructType("Index", "Standard", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>())
            {
                Modifiers = DeclarationFragments.Public with { IsIntrinsic = true },
            },
            "a Standard abstract type that is a .NET type" => sequence,
            "an abstract type only its Mist declaration lists" => clonable,
            "a source-declared abstract type" => new AbstractType("IHas", "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>()),
            _ => new ClassType("String", "Standard", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>())
            {
                Modifiers = DeclarationFragments.Public with { IsIntrinsic = true, IsOwned = true, IsReadonly = true },
            },
        };
        var wide = OwnedSlotFragments.Tuple(poke, top);
        var narrow = OwnedSlotFragments.Tuple(loud, taken);
        var union = new UnionType([wide, narrow, text]);
        var conversion = UnionConversion.Bind(representation, Local(OwnedSlotFragments.Tuple(siren, held)), union);

        Assert.Equal(uncertain ? EntryOutcome.Possible : EntryOutcome.RuledOut, Entry(conversion, narrow));
        Assert.Equal(uncertain ? EntryOutcome.Possible : EntryOutcome.Selected, Entry(conversion, wide));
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
        var literal = Written(written.EndsWith("too large", StringComparison.Ordinal) ? 300 : 1, written.StartsWith("bound to a member", StringComparison.Ordinal) ? (union, narrow) : null);

        Assert.Equal(selected ? EntryOutcome.Selected : EntryOutcome.RuledOut, Entry(UnionConversion.Bind(representation, literal, union), name));
    }

    [Fact]
    public void IdenticallyRepresentedMembersKeepDistinctTags()
    {
        var plain = OwnedSlotFragments.Tuple(poke, integer);
        var refined = OwnedSlotFragments.Tuple(poke, HandBuiltModel.Refined(integer, "Small"));
        var target = new UnionType([plain, refined]);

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

        var choices = TupleChoices.Bind(representation, tuple, target, target, (_, _) => false);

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
    public void AnUncertainConversionIsPossibleEvenWithoutARival()
    {
        var index = new StructType("Index", "Standard", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>())
        {
            Modifiers = DeclarationFragments.Public with { IsIntrinsic = true },
        };
        var candidate = OwnedSlotFragments.Tuple(poke, index);
        var conversion = UnionConversion.Bind(representation, Local(OwnedSlotFragments.Tuple(motor, integer)), new UnionType([candidate, text]));

        Assert.Equal(EntryOutcome.Possible, Entry(conversion, candidate));
    }

    [Theory]
    [InlineData("a tuple", "System.IDisposable", false)]
    [InlineData("a tuple", "System.ICloneable", false)]
    [InlineData("a tuple", "System.Collections.IStructuralEquatable", true)]
    [InlineData("an array", "System.IDisposable", false)]
    [InlineData("an array", "System.IComparable", false)]
    [InlineData("an array", "System.ICloneable", true)]
    [InlineData("an array", "System.Collections.IStructuralEquatable", true)]
    public void OnlyRuntimeContractsAreSupplied(string held, string contract, bool supplied)
    {
        var separator = contract.LastIndexOf('.');
        var definition = new AbstractType(contract[(separator + 1)..], contract[..separator], new Scope(null), null, null);
        IMistType value = held == "a tuple" ? OwnedSlotFragments.Tuple(motor, integer)
            : new ConstructedType(new ClassType("Array<,>", "Standard", new Scope(null), null, null), [motor, integer]);

        Assert.Equal(supplied, representation.Supplies(value, definition));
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
}