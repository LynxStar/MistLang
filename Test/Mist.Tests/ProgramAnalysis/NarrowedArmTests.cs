using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class NarrowedArmTests
{
    private readonly HandBuiltRefinements h = new();

    [Theory]
    [InlineData("union-property-after-its-whole-constituent")]
    [InlineData("union-property-twice")]
    [InlineData("union-property-inside-a-wider-one")]
    [InlineData("union-constituent-after-every-member-value")]
    [InlineData("union-derived-property-after-its-whole-constituent")]
    [InlineData("union-property-after-a-disjunction-holding-it")]
    [InlineData("union-property-beside-its-test")]
    [InlineData("union-property-after-the-negation-that-leaves-it")]
    [InlineData("union-disjunction-of-held-properties")]
    [InlineData("base-property-after-a-base-test")]
    [InlineData("base-property-after-a-bare-property")]
    [InlineData("unknown-property-twice")]
    [InlineData("unknown-constant-after-a-disjunction-of-types")]
    [InlineData("unknown-constants-after-a-test-of-each")]
    [InlineData("unknown-constant-inside-a-comparison")]
    [InlineData("unknown-constant-twice")]
    [InlineData("long-constant-after-an-int-of-its-value")]
    [InlineData("open-parameter-constant-twice")]
    [InlineData("optional-long-constant-after-an-int-of-its-value")]
    [InlineData("tuple-property-after-its-whole-constituent")]
    [InlineData("tuple-property-after-a-base-test")]
    [InlineData("tuple-property-after-a-disjunction-holding-it")]
    [InlineData("nested-tuple-property-after-its-whole-constituent")]
    [InlineData("tuple-property-beside-an-open-parameter-left-whole")]
    [InlineData("member-property-after-its-whole-constituent")]
    [InlineData("member-property-below-two-members")]
    [InlineData("member-property-beside-the-test-of-its-holder")]
    [InlineData("list-property-after-its-whole-constituent")]
    public void AnArmHeldWithinItsOwnType_IsUnreachable(string shape)
    {
        var (input, earlier, later) = Arms(shape);

        Assert.Equal("MIST0199", PatternAnalyzer.ArmFinding(earlier, later, input, h.Built.Interner)?.Number.Value);
    }

    [Theory]
    [InlineData("union-other-value")]
    [InlineData("union-other-constituent-of-the-same-family")]
    [InlineData("union-test-after-a-property")]
    [InlineData("union-sibling-property")]
    [InlineData("base-test-after-a-derived-property")]
    [InlineData("unknown-failed-property")]
    [InlineData("open-parameter-property-twice")]
    [InlineData("open-parameter-disjunction")]
    [InlineData("unknown-constant-after-a-disjunction-of-other-types")]
    [InlineData("unknown-constant-after-a-comparison-of-another-type")]
    [InlineData("open-parameter-constant-after-a-disjunction-of-types")]
    [InlineData("unknown-int-constant-after-a-long-of-its-value")]
    [InlineData("open-parameter-int-constant-after-a-long-of-its-value")]
    [InlineData("optional-parameter-int-constant-after-a-long-of-its-value")]
    [InlineData("union-int-constant-after-a-long-of-its-value")]
    [InlineData("tuple-property-beside-a-narrower-position")]
    [InlineData("tuple-property-after-another-value")]
    [InlineData("tuple-property-after-a-sibling")]
    [InlineData("tuple-property-beside-a-tested-open-parameter")]
    [InlineData("member-property-after-another-value")]
    [InlineData("member-property-after-another-member")]
    [InlineData("member-test-after-a-property")]
    [InlineData("member-property-after-a-negated-disjunction")]
    public void AnArmSomethingStillReaches_StaysSilent(string shape)
    {
        var (input, earlier, later) = Arms(shape);

        Assert.Null(PatternAnalyzer.ArmFinding(earlier, later, input, h.Built.Interner));
    }

    [Theory]
    [InlineData("tuple-property-beside-a-tested-open-parameter", true)]
    [InlineData("tuple-property-beside-a-tested-open-parameter-after-another-value", false)]
    [InlineData("tuple-open-parameter-left-whole-after-its-test", false)]
    [InlineData("open-parameter-property-twice", true)]
    [InlineData("open-parameter-disjunction", true)]
    [InlineData("open-parameter-constant-after-a-disjunction-of-types", true)]
    [InlineData("open-parameter-type-after-the-parameter", true)]
    [InlineData("open-parameter-type-after-another", false)]
    [InlineData("open-parameter-parameter-after-a-type", false)]
    [InlineData("open-member-type-twice", true)]
    [InlineData("open-member-constant-of-its-tested-type", true)]
    [InlineData("open-member-constant-after-a-bare-constant-of-another-type", false)]
    [InlineData("open-list-constant-of-its-tested-type", true)]
    [InlineData("open-list-constant-after-another-value", false)]
    [InlineData("open-list-longer-than-the-earlier", false)]
    [InlineData("open-list-after-an-open-prefix", true)]
    [InlineData("open-list-open-after-a-closed-one", false)]
    [InlineData("open-list-open-after-a-longer-suffix", false)]
    [InlineData("open-list-type-after-a-disjunction-holding-it", true)]
    public void AnArmOverATypeParameter_IsUnreachableOnlyWhereOneBodyServesEveryClosing(string shape, bool isCovered)
    {
        var (input, earlier, later) = Arms(shape);

        Assert.Equal(isCovered ? "MIST0199" : null, PatternAnalyzer.ArmFinding(earlier, later, input, h.Built.Interner, _ => true)?.Number.Value);
        Assert.Null(PatternAnalyzer.ArmFinding(earlier, later, input, h.Built.Interner, _ => false));
    }

    private (IMistType Input, Pattern[] Earlier, Pattern Later) Arms(string shape)
    {
        var integer = h.Int;
        var animal = HandBuiltModel.Class("Animal");
        var dog = HandBuiltModel.Class("Dog", animal);
        var cat = HandBuiltModel.Class("Cat", animal);
        var age = new Property("Age", integer, new MemberModifiers()) { DeclaringType = animal, Getter = new PropertyAccessor { IsAuto = true } };
        var pets = new UnionType([dog, integer]);
        var animals = new UnionType([animal, integer]);
        var family = new UnionType([animal, dog]);
        var unknown = UnknownType.Instance;
        var open = new TypeParameter("T", 0, new Scope(null), null);

        TypeTestPattern test(IMistType type, IMistType? constituent = null)
        {
            return new TypeTestPattern(HandBuiltModel.Node(), type, null, constituent);
        }

        PropertyPattern aged(TypeTestPattern? head, ComparisonKind kind, int bound)
        {
            var type = head?.NarrowedType ?? animal;
            return new PropertyPattern(HandBuiltModel.Node(), type,
                [new PropertySubpattern(HandBuiltModel.Node(), "Age", h.Compare(integer, kind, bound), integer, new PropertyResult(age, type, []))], typeTest: head);
        }

        PropertyPattern three(IMistType type, IMistType? constituent = null)
        {
            return aged(test(type, constituent), ComparisonKind.Equal, 3);
        }

        DisjunctionPattern any(IMistType input, params Pattern[] operands)
        {
            return new DisjunctionPattern(HandBuiltModel.Node(), input, operands);
        }

        ConjunctionPattern both(params Pattern[] operands)
        {
            return new ConjunctionPattern(HandBuiltModel.Node(), dog, operands);
        }

        ComparisonPattern equal(object value)
        {
            return h.Compare(unknown, ComparisonKind.Equal, value);
        }

        ComparisonPattern constant(IMistType input, object value)
        {
            return h.Compare(input, ComparisonKind.Equal, value is long ? h.Literal(value, h.Built.Type("Int64")) : value);
        }

        UnionType optional(IMistType present)
        {
            return new UnionType([present, h.Built.Type("Void")]);
        }

        TuplePattern pair(IMistType second, params Pattern[] elements)
        {
            return new TuplePattern(HandBuiltModel.Node(), elements, new TupleType([pets, second]), null, null);
        }

        var hold = HandBuiltModel.Class("Hold");
        var pet = new Property("Pet", pets, new MemberModifiers()) { DeclaringType = hold, Getter = new PropertyAccessor { IsAuto = true } };
        var spare = new Property("Spare", pets, new MemberModifiers()) { DeclaringType = hold, Getter = new PropertyAccessor { IsAuto = true } };
        var inner = new Property("Inner", hold, new MemberModifiers()) { DeclaringType = hold, Getter = new PropertyAccessor { IsAuto = true } };

        PropertyPattern member(Property property, Pattern pattern, TypeTestPattern? head = null)
        {
            return new PropertyPattern(HandBuiltModel.Node(), hold,
                [new PropertySubpattern(HandBuiltModel.Node(), property.Name, pattern, property.Type, new PropertyResult(property, hold, []))], typeTest: head);
        }

        var content = new Property("Raw", open, new MemberModifiers()) { DeclaringType = hold, Getter = new PropertyAccessor { IsAuto = true } };

        PropertyPattern raw(Pattern pattern)
        {
            return member(content, pattern);
        }

        ListPattern items(IMistType element, params Pattern?[] elements)
        {
            return new ListPattern(HandBuiltModel.Node(), [.. elements.Select(each => new ListPatternElement(each, each is null, each is null ? null : element))], unknown);
        }

        ConjunctionPattern wideOne(int value = 1)
        {
            return both(test(h.Built.Type("Int64")), h.Compare(open, ComparisonKind.Equal, value));
        }

        var whole = new CatchAllPattern(HandBuiltModel.Node(), integer, null);
        var one = h.Compare(integer, ComparisonKind.Equal, 1);
        var petPair = new TupleType([pets, integer]);
        var animalPair = new TupleType([animal, integer]);
        var openPair = new TupleType([pets, open]);
        var nestedPair = new TupleType([petPair, integer]);
        var wide = h.Built.Type("Int64");
        var above = aged(test(dog, dog), ComparisonKind.GreaterThan, 2);
        var rest = aged(test(dog, dog), ComparisonKind.LessThanOrEqual, 2);

        return shape switch
        {
            "union-property-after-its-whole-constituent" => (pets, [test(integer, integer), test(dog, dog)], three(dog, dog)),
            "union-property-twice" => (pets, [three(dog, dog)], three(dog, dog)),
            "union-property-inside-a-wider-one" => (pets, [above], three(dog, dog)),
            "union-constituent-after-every-member-value" => (pets, [above, rest], test(dog, dog)),
            "union-derived-property-after-its-whole-constituent" => (animals, [test(animal, animal)], three(dog, animal)),
            "union-property-after-a-disjunction-holding-it" => (pets, [any(pets, test(integer, integer), three(dog, dog))], three(dog, dog)),
            "union-property-beside-its-test" => (pets, [both(test(dog, dog), aged(null, ComparisonKind.Equal, 3))], three(dog, dog)),
            "union-property-after-the-negation-that-leaves-it"
                => (pets, [new NegatedPattern(HandBuiltModel.Node(), pets, three(dog, dog))], aged(test(dog, dog), ComparisonKind.Equal, 4)),
            "union-disjunction-of-held-properties" => (pets, [above], any(pets, three(dog, dog), aged(test(dog, dog), ComparisonKind.Equal, 4))),
            "base-property-after-a-base-test" => (animal, [test(dog)], three(dog)),
            "base-property-after-a-bare-property" => (animal, [aged(null, ComparisonKind.Equal, 3)], three(dog)),
            "unknown-property-twice" => (unknown, [three(dog)], three(dog)),
            "union-other-value" => (pets, [three(dog, dog)], aged(test(dog, dog), ComparisonKind.Equal, 4)),
            "union-other-constituent-of-the-same-family" => (family, [test(animal, animal)], three(dog, dog)),
            "union-test-after-a-property" => (pets, [three(dog, dog)], test(dog, dog)),
            "union-sibling-property" => (animals, [three(cat, animal)], three(dog, animal)),
            "base-test-after-a-derived-property" => (animal, [three(dog)], three(animal)),
            "unknown-failed-property"
                => (unknown, [new PropertyPattern(HandBuiltModel.Node(), dog, three(dog).Subpatterns, typeTest: test(dog)) { IsFailed = true }], three(dog)),
            "open-parameter-property-twice" => (open, [three(dog)], three(dog)),
            "open-parameter-disjunction" => (open, [any(open, test(integer), test(dog))], three(dog)),
            "unknown-constant-after-a-disjunction-of-types" => (unknown, [any(unknown, test(integer), test(h.String))], equal("a")),
            "unknown-constants-after-a-test-of-each" => (unknown, [test(integer), test(h.String)], any(unknown, equal("a"), equal(3))),
            "unknown-constant-inside-a-comparison" => (unknown, [h.Compare(unknown, ComparisonKind.GreaterThan, 3)], equal(5)),
            "unknown-constant-after-a-disjunction-of-other-types" => (unknown, [any(unknown, test(integer), test(dog))], equal("a")),
            "unknown-constant-after-a-comparison-of-another-type"
                => (unknown, [h.Compare(unknown, ComparisonKind.GreaterThan, h.Literal(3L, h.Built.Type("Int64")))], equal(5)),
            "open-parameter-constant-after-a-disjunction-of-types" => (open, [any(open, test(integer), test(h.String))], h.Compare(open, ComparisonKind.Equal, "a")),
            "unknown-constant-twice" => (unknown, [equal(h.Literal(1L, wide))], equal(h.Literal(1L, wide))),
            "unknown-int-constant-after-a-long-of-its-value" => (unknown, [equal(h.Literal(1L, wide))], equal(1)),
            "long-constant-after-an-int-of-its-value" => (wide, [h.Compare(wide, ComparisonKind.Equal, 1)], h.Compare(wide, ComparisonKind.Equal, h.Literal(1L, wide))),
            "open-parameter-constant-twice" => (open, [constant(open, 1L)], constant(open, 1L)),
            "open-parameter-int-constant-after-a-long-of-its-value" => (open, [constant(open, 1L)], constant(open, 1)),
            "optional-parameter-int-constant-after-a-long-of-its-value" => (optional(open), [constant(optional(open), 1L)], constant(optional(open), 1)),
            "union-int-constant-after-a-long-of-its-value" => (new UnionType([integer, wide]), [constant(new UnionType([integer, wide]), 1L)], constant(new UnionType([integer, wide]), 1)),
            "optional-long-constant-after-an-int-of-its-value" => (optional(wide), [constant(optional(wide), 1)], constant(optional(wide), 1L)),
            "tuple-property-after-its-whole-constituent" => (petPair, [pair(integer, test(dog, dog), whole)], pair(integer, three(dog, dog), one)),
            "tuple-property-after-a-base-test" => (animalPair, [pair(integer, test(dog), whole)], pair(integer, three(dog), one)),
            "tuple-property-after-a-disjunction-holding-it"
                => (petPair, [pair(integer, any(pets, test(integer, integer), test(dog, dog)), whole)], pair(integer, three(dog, dog), one)),
            "nested-tuple-property-after-its-whole-constituent"
                => (nestedPair, [pair(integer, pair(integer, test(dog, dog), whole), whole)], pair(integer, pair(integer, three(dog, dog), one), one)),
            "tuple-property-beside-an-open-parameter-left-whole" => (openPair, [pair(open, test(dog, dog), whole)], pair(open, three(dog, dog), test(open))),
            "tuple-property-beside-a-narrower-position" => (petPair, [pair(integer, test(dog, dog), one)], pair(integer, three(dog, dog), whole)),
            "tuple-property-after-another-value" => (petPair, [pair(integer, aged(test(dog, dog), ComparisonKind.Equal, 4), whole)], pair(integer, three(dog, dog), one)),
            "tuple-property-after-a-sibling" => (animalPair, [pair(integer, test(cat), whole)], pair(integer, three(dog), one)),
            "tuple-property-beside-a-tested-open-parameter" => (openPair, [pair(open, test(dog, dog), test(open))], pair(open, three(dog, dog), test(open))),
            "tuple-property-beside-a-tested-open-parameter-after-another-value"
                => (openPair, [pair(open, aged(test(dog, dog), ComparisonKind.Equal, 4), test(open))], pair(open, three(dog, dog), test(open))),
            "tuple-open-parameter-left-whole-after-its-test" => (openPair, [pair(open, test(dog, dog), test(open))], pair(open, three(dog, dog), whole)),
            "member-property-after-its-whole-constituent" => (hold, [member(pet, test(dog, dog))], member(pet, three(dog, dog))),
            "member-property-below-two-members" => (hold, [member(inner, member(pet, test(dog, dog)))], member(inner, member(pet, three(dog, dog)))),
            "member-property-beside-the-test-of-its-holder"
                => (unknown, [member(pet, test(dog, dog), test(hold))], member(pet, three(dog, dog), test(hold))),
            "member-property-after-another-value" => (hold, [member(pet, aged(test(dog, dog), ComparisonKind.Equal, 4))], member(pet, three(dog, dog))),
            "member-property-after-another-member" => (hold, [member(spare, test(dog, dog))], member(pet, three(dog, dog))),
            "member-test-after-a-property" => (hold, [member(pet, three(dog, dog))], member(pet, test(dog, dog))),
            "member-property-after-a-negated-disjunction"
                => (hold, [member(pet, new NegatedPattern(HandBuiltModel.Node(), pets, any(pets, test(integer, integer), three(dog, dog))))], member(pet, three(dog, dog))),
            "list-property-after-its-whole-constituent" => (unknown, [items(pets, test(dog, dog))], items(pets, three(dog, dog))),
            "open-parameter-type-after-the-parameter" => (open, [test(open)], three(dog)),
            "open-parameter-type-after-another" => (open, [test(cat)], three(dog)),
            "open-parameter-parameter-after-a-type" => (open, [test(dog)], test(open)),
            "open-member-type-twice" => (hold, [raw(test(wide))], raw(test(wide))),
            "open-member-constant-of-its-tested-type" => (hold, [raw(wideOne())], raw(both(test(wide), h.Compare(open, ComparisonKind.Equal, h.Literal(1L, wide))))),
            "open-member-constant-after-a-bare-constant-of-another-type" => (hold, [raw(h.Compare(open, ComparisonKind.Equal, 1))], raw(wideOne())),
            "open-list-constant-of-its-tested-type" => (unknown, [items(open, wideOne())], items(open, h.Compare(open, ComparisonKind.Equal, h.Literal(1L, wide)))),
            "open-list-constant-after-another-value" => (unknown, [items(open, wideOne(2))], items(open, wideOne())),
            "open-list-longer-than-the-earlier" => (unknown, [items(open, test(wide))], items(open, test(wide), test(wide))),
            "open-list-after-an-open-prefix" => (unknown, [items(open, test(wide), null)], items(open, wideOne(), test(dog))),
            "open-list-open-after-a-closed-one" => (unknown, [items(open, test(wide))], items(open, test(wide), null)),
            "open-list-open-after-a-longer-suffix" => (unknown, [items(open, null, test(wide))], items(open, test(wide), null)),
            "open-list-type-after-a-disjunction-holding-it" => (unknown, [items(open, any(open, test(wide), test(dog)))], items(open, three(dog))),
            _ => throw new ArgumentOutOfRangeException(nameof(shape)),
        };
    }
}