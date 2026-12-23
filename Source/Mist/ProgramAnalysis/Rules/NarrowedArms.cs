using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// Judges an arm against the values of the type its own head tests, where the switch input is wider than that type
/// (a base class, <c>unknown</c>, a union constituent) and <see cref="MatchedSpaces"/> cannot state the arm over it.
/// A tuple arm is judged with each of its positions narrowed so.
/// An earlier arm counts only where it tests the same constituent, and only for the part that can be read exactly.
/// A part left out makes an arm smaller but its negation larger, so a negated pattern is read whole or not at all.
/// Over an open type parameter only a constant is judged, within its own type, and at any other tuple position of one
/// only a catch-all counts: closing the parameter with a union moves its tests into guards, which C# accepts, while a
/// constant over a union is refused whatever the arms before it are.
/// </summary>
internal static class NarrowedArms
{
    public static bool Covered(IReadOnlyList<Pattern> earlier, Pattern later, IMistType input, TypeInterner interner)
    {
        if(later.IsFailed)
        {
            return false;
        }

        if(later is DisjunctionPattern every)
        {
            return every.Operands.All(operand => Covered(earlier, operand, input, interner));
        }

        if(Narrowed(later, input, interner) is not { } within)
        {
            return false;
        }

        return MatchedValues.Covered(earlier.SelectMany(Alternatives).Select(within.Read).OfType<Pattern>(), within.Read(later) ?? later, within.Target);
    }

    private static Within? Narrowed(Pattern later, IMistType input, TypeInterner interner)
    {
        if(later is TuplePattern { TestedType: null, Constituent: null, OpenPack: null, CorrelatedInput: null } tuple)
        {
            return Elements(input) is { } types && types.Count == tuple.Elements.Count ? Narrowed(tuple, types, interner) : null;
        }

        var members = OpenMembers(later, interner);

        return Target(later, input) is var (target, constituent) && !ReferenceEquals(target, input) && target is not (UnionType or UnknownType or ErrorType)
            ? new Within(target, constituent, interner) { Parameter = input as TypeParameter, Members = members }
            : members.Count > 0 ? new Within(input, null, interner) { Members = members } : null;
    }

    private static Dictionary<object, Within> OpenMembers(Pattern later, TypeInterner interner)
    {
        var members = new Dictionary<object, Within>(ReferenceEqualityComparer.Instance);

        foreach(var member in later is PropertyPattern property ? property.Subpatterns : [])
        {
            if(MatchedSpaces.Storage(member.Member) is { } storage && OpenMember(member, interner) is { } within)
            {
                _ = members.TryAdd(storage, within);
            }
        }

        return members;
    }

    private static Within? OpenMember(PropertySubpattern member, TypeInterner interner)
    {
        return member.MemberType is TypeParameter ? Narrowed(member.Pattern, member.MemberType, interner)
            : OpenMembers(member.Pattern, interner) is { Count: > 0 } members ? new Within(member.MemberType, null, interner) { Members = members }
            : null;
    }

    private static Within? Narrowed(TuplePattern tuple, IReadOnlyList<IMistType> types, TypeInterner interner)
    {
        var positions = tuple.Elements.Zip(types, (element, type) => (Within: Narrowed(element, type, interner), Type: type)).ToList();

        return positions.TrueForAll(position => position.Within is null)
            ? null
            : new Within(new TupleType([.. positions.Select(position => position.Within?.Target ?? position.Type)]), null, interner)
            {
                Positions = [.. positions.Select(position => position.Within ?? new Within(position.Type, null, interner) { IsWhole = true })],
            };
    }

    private static IReadOnlyList<IMistType>? Elements(IMistType input)
    {
        return Requirement.Unrefined(input) switch
        {
            INamedTupleType named => named.Underlying.ElementTypes,
            ITupleType tuple => tuple.ElementTypes,
            _ => null,
        };
    }

    private static (IMistType Type, IMistType? Constituent)? Target(Pattern later, IMistType input)
    {
        if(input is UnknownType or TypeParameter && later is ComparisonPattern { Kind: ComparisonKind.Equal, Bound: LiteralExpression literal })
        {
            return (literal.Type, null);
        }

        return input is not TypeParameter && Head(later) is { Refinement: null, TestsAbsence: false, IsFailed: false, TupleSlotConstituents.Count: < 2 } head
            && Requirement.Refined(head.NarrowedType) is null
                ? (head.NarrowedType, head.Constituent)
                : null;
    }

    private static TypeTestPattern? Head(Pattern pattern)
    {
        return pattern switch
        {
            TypeTestPattern test => test,
            PropertyPattern property => property.TypeTest,
            ConjunctionPattern conjunction => Head(conjunction.Operands[0]),
            _ => null,
        };
    }

    private static IEnumerable<Pattern> Alternatives(Pattern pattern)
    {
        return pattern is DisjunctionPattern any ? any.Operands.SelectMany(Alternatives) : [pattern];
    }

    private sealed class Within(IMistType target, IMistType? tested, TypeInterner interner)
    {
        public IMistType Target => target;

        public IReadOnlyList<Within>? Positions { get; init; }

        public bool IsWhole { get; init; }

        public bool IsExact { get; init; }

        public TypeParameter? Parameter { get; init; }

        public IReadOnlyDictionary<object, Within> Members { get; init; } = new Dictionary<object, Within>();

        public Pattern? Read(Pattern pattern)
        {
            return IsWhole ? target is TypeParameter && pattern is not CatchAllPattern ? null : pattern
                : Positions is { } positions ? Read(pattern, positions)
                : Read(pattern, tested);
        }

        private Within Exactly()
        {
            return IsExact ? this : new Within(target, tested, interner)
            {
                Positions = Positions?.Select(position => position.Exactly()).ToList(),
                IsWhole = IsWhole,
                IsExact = true,
                Parameter = Parameter,
                Members = Members.ToDictionary(member => member.Key, member => member.Value.Exactly(), ReferenceEqualityComparer.Instance),
            };
        }

        private Pattern? ReadPosition(Pattern pattern)
        {
            return IsWhole || IsExact || pattern is not DisjunctionPattern ? Read(pattern)
                : Alternatives(pattern).Select(Read).OfType<Pattern>().ToList() is { Count: > 0 } read ? new DisjunctionPattern(pattern.Node, target, read)
                : null;
        }

        private TuplePattern? Read(Pattern pattern, IReadOnlyList<Within> positions)
        {
            return pattern is TuplePattern { OpenPack: null, CorrelatedInput: null, IsFailed: false } tuple && tuple.Elements.Count == positions.Count
                && All(tuple.Elements.Zip(positions, (element, position) => position.ReadPosition(element))) is { } elements
                    ? new TuplePattern(tuple.Node, elements, target, null, null)
                    : null;
        }

        private Pattern? Read(Pattern pattern, IMistType? constituent)
        {
            return pattern switch
            {
                CatchAllPattern => pattern,
                TypeTestPattern test => Read(test, constituent),
                PropertyPattern { TypeTest: { } head } property => Read(head, constituent) is { } test ? Read(property, test) : null,
                PropertyPattern property => constituent is null ? Read(property, null) : null,
                ComparisonPattern comparison => IsTarget(comparison.NarrowedType is UnknownType or TypeParameter ? comparison.Bound.Type : comparison.NarrowedType) ? pattern : null,
                NegatedPattern negated => Exactly().Read(negated.Operand, constituent) is { } operand ? new NegatedPattern(negated.Node, target, operand) : null,
                ConjunctionPattern conjunction => Read(conjunction, constituent),
                DisjunctionPattern any => All(any.Operands.Select(operand => Read(operand, constituent))) is { } operands
                    ? new DisjunctionPattern(any.Node, target, operands)
                    : null,
                _ => null,
            };
        }

        private PropertyPattern? Read(PropertyPattern property, TypeTestPattern? test)
        {
            var subpatterns = new List<PropertySubpattern>();

            foreach(var member in property.Subpatterns)
            {
                if(MatchedSpaces.Storage(member.Member) is not { } storage || !Members.TryGetValue(storage, out var within))
                {
                    subpatterns.Add(member);
                }
                else if(within.ReadPosition(member.Pattern) is { } pattern)
                {
                    subpatterns.Add(member with { Pattern = pattern, MemberType = within.Target });
                }
                else
                {
                    return null;
                }
            }

            return new PropertyPattern(property.Node, test is null ? property.NarrowedType : target, subpatterns, null, test) { IsFailed = property.IsFailed };
        }

        private ConjunctionPattern? Read(ConjunctionPattern conjunction, IMistType? constituent)
        {
            var operands = new List<Pattern?>();

            foreach(var operand in ConjunctionConstants.Narrowed(conjunction.Operands, tested => tested is not TypeParameter, _ => true))
            {
                operands.Add(Read(operand, constituent));
                constituent = Head(operand) is null ? constituent : null;
            }

            return All(operands) is { } read ? new ConjunctionPattern(conjunction.Node, target, read) : null;
        }

        private TypeTestPattern? Read(TypeTestPattern test, IMistType? constituent)
        {
            if(test.IsFailed || test.TestsAbsence || !MatchedSpaces.SameConstituent(test.Constituent, constituent))
            {
                return null;
            }

            if(Parameter is not null && !IsTarget(test.NarrowedType))
            {
                return ReferenceEquals(test.NarrowedType, Parameter) ? new TypeTestPattern(test.Node, target, null) : null;
            }

            return test.Refinement is null && Requirement.Refined(test.NarrowedType) is null
                && PatternAnalyzer.IsAlways(ConversionClassifier.Normalized(target, interner), ConversionClassifier.Normalized(test.NarrowedType, interner))
                    ? new TypeTestPattern(test.Node, target, null)
                    : test;
        }

        private bool IsTarget(IMistType type)
        {
            return ReferenceEquals(type, target) || ConversionRelation.IsIdentity(ConversionRelation.Unrefined(type), target);
        }

        private static IReadOnlyList<Pattern>? All(IEnumerable<Pattern?> patterns)
        {
            var read = patterns.ToList();
            return read.Contains(null) ? null : [.. read.OfType<Pattern>()];
        }
    }
}