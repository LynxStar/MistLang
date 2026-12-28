using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Refinements;

/// <summary>
/// A union carrier has one slot no constituent arm fills: C# sees those arms as property patterns on the
/// carrier and runs a catch-all after all of them, and refusing that catch-all is an open policy, not a
/// containment fact.
/// </summary>
internal static partial class MatchedSpaces
{
    private const int BoxLimit = 256;

    public static ValueAlgebra<object>? Of(IMistType input, IEmittedConversions? refusing = null)
    {
        return Of(input, nullable: true, refusing);
    }

    // Structural arms miss null references, so classes and sequences keep a catch-all/negation slot:
    // Covered must allow everything C# can run. Optional held values omit it because absence is that null.
    // A pattern is refused only for what no run can match, so refusing reads each getter call as its own value,
    // and leaves out flags, whose tests run as guards C# never judges.
    private static ValueAlgebra<object>? Of(IMistType input, bool nullable, IEmittedConversions? refusing)
    {
        if(FlagSpaces.Of(input) is { } flags)
        {
            return refusing is not null ? null : flags;
        }

        if(MatchedValues.Scalar(input) is { } scalar)
        {
            return scalar;
        }

        var structure = Structure(Requirement.Unrefined(input));

        return structure switch
        {
            UnionType union when OptionalUnion.IsOptional(union) => Optional(union, refusing),
            UnionType union => Carrier(union),
            ITupleType tuple => Product(tuple, refusing),
            _ when structure.FullyQualifiedName == WellKnownTypes.String.FullyQualifiedName => Text(structure, nullable),
            _ when Lengths.IsSized(structure) => Sequence(structure, nullable, refusing),
            _ => Members(structure, nullable, refusing),
        };
    }

    private static ValueAlgebra<object> Element(IMistType type, IEmittedConversions? refusing, bool nullable = true)
    {
        if(Of(type, nullable, refusing) is { } space)
        {
            return space;
        }

        var value = Token(pattern => pattern is TypeTestPattern { Refinement: null } test && Same(test.NarrowedType, type));

        return refusing is not null && nullable && !refusing.IsValue(type) ? WithNull(value) : value;
    }

    private static ValueAlgebra<object> WithNull(ValueAlgebra<object> value)
    {
        var absent = Token(_ => false);

        return Sum([value, absent], pattern => value.Primary(pattern, value) is { } held ? [held, absent.Nothing] : null);
    }

    private static bool IsReference(IMistType structure)
    {
        return Definition(structure) is ClassType or AbstractType;
    }

    private static IMistType Definition(IMistType type)
    {
        return Structure(type) is var structure && structure is ConstructedType constructed ? constructed.Definition : structure;
    }

    private static ValueAlgebra<object> Optional(UnionType union, IEmittedConversions? refusing)
    {
        var value = Element(union.Constituents.First(constituent => !OptionalUnion.IsVoid(constituent)), refusing, nullable: false);
        var absent = Token(_ => false);

        return Sum([value, absent], pattern => pattern is TypeTestPattern { TestsAbsence: true }
            ? [value.Nothing, absent.Everything]
            : value.Primary(pattern, value) is { } held ? [held, absent.Nothing] : null);
    }

    private static ValueAlgebra<object> Carrier(UnionType union)
    {
        var slots = Enumerable.Range(0, union.Constituents.Count + 1).Select(_ => Token(_ => false)).ToList();

        return Sum(slots, pattern =>
        {
            var test = pattern switch
            {
                TypeTestPattern typeTest => typeTest,
                PropertyPattern { TypeTest: { } typeTest, Subpatterns.Count: 0 } => typeTest,
                _ => null,
            };

            return test?.Constituent is { } constituent && Same(test.NarrowedType, constituent) && union.Constituents.Any(member => SameConstituent(member, constituent))
                ? [.. slots.Select((slot, i) => i < union.Constituents.Count && SameConstituent(union.Constituents[i], constituent) ? slot.Everything : slot.Nothing)]
                : null;
        });
    }

    // Two refinements of one declaration may close it over different values, which TypeIdentity does not compare.
    internal static bool SameConstituent(IMistType? left, IMistType? right)
    {
        return ReferenceEquals(left, right) || (left is not null && right is not null
            && !ContractImplication.HasRefinement(left) && !ContractImplication.HasRefinement(right) && TypeIdentity.Same(left, right));
    }

    private static ValueAlgebra<object> Sum(IReadOnlyList<ValueAlgebra<object>> slots, Func<Pattern, object[]?> primary)
    {
        return new ValueAlgebra<object[]>(
            [.. slots.Select(slot => slot.Everything)],
            [.. slots.Select(slot => slot.Nothing)],
            (left, right) => Zip(slots, left, right, (slot, mine, theirs) => slot.And(mine, theirs)),
            (left, right) => Zip(slots, left, right, (slot, mine, theirs) => slot.Or(mine, theirs)),
            values => Zip(slots, values, values, (slot, mine, _) => slot.Not(mine)),
            (values, other) => slots.Select((slot, i) => slot.IsSubsetOf(values[i], other[i])).All(subset => subset),
            (pattern, _) => primary(pattern)).Erased();
    }

    private static object[]? Zip(
        IReadOnlyList<ValueAlgebra<object>> slots, object[] left, object[] right, Func<ValueAlgebra<object>, object, object, object?> combine)
    {
        var result = new object[slots.Count];

        for(var i = 0; i < slots.Count; i++)
        {
            if(combine(slots[i], left[i], right[i]) is not { } part)
            {
                return null;
            }

            result[i] = part;
        }

        return result;
    }

    private static ValueAlgebra<object> Product(ITupleType tuple, IEmittedConversions? refusing)
    {
        var boxes = new Boxes(tuple.ElementTypes.Select(type => Element(type, refusing)));
        IReadOnlyList<object?[]> everything = [Boxes.Everything];

        return new ValueAlgebra<IReadOnlyList<object?[]>>(
            everything, [],
            boxes.Meet,
            (left, right) => Limited([.. left, .. right]),
            values => boxes.Subtract(everything, values),
            (values, other) => boxes.Subtract(values, other) is { Count: 0 },
            (pattern, _) => pattern switch
            {
                TuplePattern positional when positional.Elements.Count == boxes.Count => boxes.Read(positional.Elements),
                TypeTestPattern { Refinement: null } test when Same(test.NarrowedType, tuple) => everything,
                _ => null,
            }).Erased();
    }

    private static ValueAlgebra<object> Token(Func<Pattern, bool> whole)
    {
        var one = Admitted.Exactly(0);

        return new ValueAlgebra<Admitted>(
            one, Admitted.Nothing,
            (left, right) => left.And(right), (left, right) => left.Or(right), values => values.Not().And(one),
            (values, other) => values.IsSubsetOf(other),
            (pattern, self) => whole(pattern) ? self.Everything : null).Erased();
    }

    private static bool Same(IMistType tested, IMistType type)
    {
        return ReferenceEquals(Structure(tested), Structure(type)) || ConversionRelation.IsIdentity(Structure(tested), Structure(type));
    }

    private static bool Tests(TypeTestPattern test, IMistType type)
    {
        return !test.TestsAbsence && (Same(Requirement.Unrefined(test.NarrowedType), type) || (test.Refinement is null && Inherits(type, test.NarrowedType)));
    }

    // A struct value converts to each struct closing it inherits, so a test of one passes every value as a test of its
    // own type does (struct-inheritance Requirement 4). C# relates class types itself, so only structs are followed.
    // A struct value is never null, so a test of an abstract it implements passes it too. An abstract with a dependent
    // parameter is left out: its test can compare the slot when the program runs, and C# then runs the later arm.
    private static bool Inherits(IMistType type, IMistType tested)
    {
        if(Definition(tested) is AbstractType contract)
        {
            return Definition(type) is StructType && !contract.TypeParametersList.Exists(parameter => parameter.IsDependent) && ConversionRelation.Inherits(type, tested);
        }

        var visited = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var pending = new Queue<IMistType>([type]);

        while(pending.TryDequeue(out var each))
        {
            if(Definition(each) is not StructType definition || !visited.Add(definition))
            {
                continue;
            }

            if(!ReferenceEquals(each, type) && Same(tested, each))
            {
                return true;
            }

            foreach(var ancestor in ConversionRelation.Bases(each))
            {
                pending.Enqueue(Structure(ancestor));
            }
        }

        return false;
    }

    private static IMistType Structure(IMistType type)
    {
        return type switch
        {
            TypeAlias { AliasedType: { } aliased } => Structure(aliased),
            INamedTupleType named => named.Underlying,
            _ => type,
        };
    }

    private static IReadOnlyList<object?[]>? Limited(List<object?[]> boxes)
    {
        return boxes.Count > BoxLimit ? null : boxes;
    }
}