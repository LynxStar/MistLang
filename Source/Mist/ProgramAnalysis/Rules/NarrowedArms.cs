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
/// A tuple or list arm is judged with each of its positions narrowed so, and a property arm with each member it tests.
/// An earlier arm counts only where it tests the same constituent, and only for the part that can be read exactly.
/// A constant over a type parameter is judged within its own type, since C# refuses one over a union whatever the arms
/// before it are. A test of the parameter, and a constant in a list or beside another narrowed member, is judged only
/// where <see cref="SharedBodies"/> holds the parameter; elsewhere only a catch-all counts for its position, since that
/// test can become a guard. Each is a pass of its own: narrowing more positions can leave an earlier arm unreadable.
/// </summary>
internal static class NarrowedArms
{
    public static bool Covered(
        IReadOnlyList<Pattern> earlier, Pattern later, IMistType input, TypeInterner interner, Func<TypeParameter, bool>? isShared = null)
    {
        if(later.IsFailed)
        {
            return false;
        }

        if(later is DisjunctionPattern every)
        {
            return every.Operands.All(operand => Covered(earlier, operand, input, interner, isShared));
        }

        if(Covered(earlier, later, Narrowed(later, input, new Pass(Judged.Constants, interner)))
            || Covered(earlier, later, Narrowed(later, input, new Pass(Judged.KnownTypes, interner))))
        {
            return true;
        }

        var open = new Pass(Judged.OpenTypes, interner);

        return isShared is not null && Narrowed(later, input, open) is { } within && open.Opened.Count > 0
            && Covered(earlier, later, within) && open.Opened.All(isShared);
    }

    private static bool Covered(IReadOnlyList<Pattern> earlier, Pattern later, Within? within)
    {
        return within is not null && MatchedValues.Covered(
            earlier.SelectMany(Alternatives).Select(pattern => within.Read(pattern, Reading.Covering)).OfType<Pattern>(), within.Read(later, Reading.Judged) ?? later, within.Target);
    }

    private static Within? Narrowed(Pattern later, IMistType input, Pass pass)
    {
        if(later is TuplePattern { TestedType: null, Constituent: null, OpenPack: null, CorrelatedInput: null } tuple)
        {
            return Elements(input) is { } types && types.Count == tuple.Elements.Count ? Narrowed(tuple.Elements, types, pass) : null;
        }

        if(later is ListPattern list && pass.Judged is not Judged.Constants)
        {
            return Row.Of(list) is { } row ? Narrowed(row.Patterns, row.Types, pass, row) : null;
        }

        if(input is TypeParameter parameter)
        {
            if(pass.Judged is Judged.KnownTypes || (pass.Judged is Judged.Constants && later is not ComparisonPattern)
                || Target(later, input) is not var (named, _) || named is UnionType or UnknownType or ErrorType)
            {
                return null;
            }

            pass.Opened.UnionWith([parameter, .. TypeParameterOccurrences.In(named)]);
            return new Within(named, null, pass.Interner) { Members = Members(later, pass), Parameter = parameter, IsOpened = pass.Judged is Judged.OpenTypes };
        }

        var members = Members(later, pass);

        return Target(later, input) is var (target, constituent) && !ReferenceEquals(target, input) && target is not (UnionType or UnknownType or ErrorType)
            ? new Within(target, constituent, pass.Interner) { Members = members }
            : members.Count > 0 ? new Within(input, null, pass.Interner) { Members = members } : null;
    }

    private static Dictionary<object, Within> Members(Pattern later, Pass pass)
    {
        var members = new Dictionary<object, Within>(ReferenceEqualityComparer.Instance);

        foreach(var member in Subpatterns(later, pass))
        {
            if(MatchedSpaces.Storage(member.Member) is { } storage && Narrowed(member, pass) is { } within)
            {
                _ = members.TryAdd(storage, within);
            }
        }

        return members;
    }

    private static Within? Narrowed(PropertySubpattern member, Pass pass)
    {
        return pass.Judged is not Judged.Constants || member.MemberType is TypeParameter ? Narrowed(member.Pattern, member.MemberType, pass)
            : Members(member.Pattern, pass) is { Count: > 0 } members ? new Within(member.MemberType, null, pass.Interner) { Members = members }
            : null;
    }

    private static IEnumerable<PropertySubpattern> Subpatterns(Pattern pattern, Pass pass)
    {
        return pattern switch
        {
            PropertyPattern property => property.Subpatterns,
            ConjunctionPattern every when pass.Judged is not Judged.Constants => every.Operands.SelectMany(operand => Subpatterns(operand, pass)),
            _ => [],
        };
    }

    private static Within? Narrowed(
        IReadOnlyList<Pattern> elements, IReadOnlyList<IMistType> types, Pass pass, Row? row = null)
    {
        var positions = elements.Zip(types, (element, type) => (Within: Narrowed(element, type, pass), Type: type)).ToList();

        return positions.TrueForAll(position => position.Within is null)
            ? null
            : new Within(new TupleType([.. positions.Select(position => position.Within?.Target ?? position.Type)]), null, pass.Interner)
            {
                Positions = [.. positions.Select(position => position.Within ?? new Within(position.Type, null, pass.Interner) { IsWhole = true })],
                Row = row,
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

        return Head(later) is { Refinement: null, TestsAbsence: false, IsFailed: false, TupleSlotConstituents.Count: < 2 } head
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

    private enum Judged
    {
        Constants,
        KnownTypes,
        OpenTypes,
    }

    private sealed record Pass(Judged Judged, TypeInterner Interner)
    {
        public HashSet<TypeParameter> Opened { get; } = new(ReferenceEqualityComparer.Instance);
    }

    private sealed record Row(IReadOnlyList<Pattern> Patterns, IReadOnlyList<IMistType> Types, int Prefix, bool IsOpen)
    {
        public static Row? Of(ListPattern list)
        {
            var elements = list.Elements.Where(element => !element.IsSlice).ToList();
            var slices = list.Elements.Where(element => element.IsSlice).ToList();
            var types = elements.Select(element => element.ScrutineeType).OfType<IMistType>().ToList();

            return list is { IsFailed: false, Reads: null, Slice: null } && types.Count == elements.Count
                && slices.Count < 2 && slices.TrueForAll(slice => slice.Subpattern is null or CatchAllPattern)
                    ? new Row([.. elements.Select(element => element.Subpattern).OfType<Pattern>()], types,
                        list.Elements.TakeWhile(element => !element.IsSlice).Count(), slices.Count > 0)
                    : null;
        }

        public IReadOnlyList<Pattern>? Under(Row judged)
        {
            var free = judged.Patterns.Count - Patterns.Count;
            var fits = !IsOpen ? !judged.IsOpen && free == 0
                : free >= 0 && (!judged.IsOpen || (Prefix <= judged.Prefix && Patterns.Count - Prefix <= judged.Patterns.Count - judged.Prefix));

            return !fits ? null
                : [
                    .. Patterns.Take(Prefix),
                    .. Enumerable.Range(Prefix, free).Select(position => new CatchAllPattern(judged.Patterns[position].Node, judged.Types[position], null)),
                    .. Patterns.Skip(Prefix),
                ];
        }
    }

    /// <summary>
    /// How much of an arm a reading has to keep. An earlier arm may drop an alternative that cannot be read, since it then
    /// only covers less, but a negation within it may not, since the arm would then cover more. The judged arm keeps every
    /// value it matches, a test of an open position included.
    /// </summary>
    private enum Reading
    {
        Covering,
        Exact,
        Judged,
    }

    private sealed class Within(IMistType target, IMistType? tested, TypeInterner interner)
    {
        public IMistType Target => target;

        public IReadOnlyList<Within>? Positions { get; init; }

        public IReadOnlyDictionary<object, Within> Members { get; init; } = new Dictionary<object, Within>();

        public TypeParameter? Parameter { get; init; }

        public bool IsOpened { get; init; }

        public Row? Row { get; init; }

        public bool IsWhole { get; init; }

        public Pattern? Read(Pattern pattern, Reading reading)
        {
            return IsWhole ? target is TypeParameter && pattern is not CatchAllPattern && reading is not Reading.Judged ? null : pattern
                : Positions is { } positions ? Read(pattern, positions, reading)
                : Read(pattern, tested, reading);
        }

        private Pattern? ReadPosition(Pattern pattern, Reading reading)
        {
            return IsWhole || reading is not Reading.Covering || pattern is not DisjunctionPattern ? Read(pattern, reading)
                : Alternatives(pattern).Select(each => Read(each, reading)).OfType<Pattern>().Where(IsReadable).ToList() is { Count: > 0 } read ? new DisjunctionPattern(pattern.Node, target, read)
                : null;
        }

        private bool IsReadable(Pattern pattern)
        {
            return MatchedValues.Covered([pattern], pattern, target);
        }

        private Pattern? Read(Pattern pattern, IReadOnlyList<Within> positions, Reading reading)
        {
            return pattern is CatchAllPattern ? pattern
                : ElementsOf(pattern) is { } matched && matched.Count == positions.Count
                    && All(matched.Zip(positions, (element, position) => position.ReadPosition(element, reading))) is { } elements
                        ? new TuplePattern(pattern.Node, elements, target, null, null)
                        : null;
        }

        private IReadOnlyList<Pattern>? ElementsOf(Pattern pattern)
        {
            return Row is { } judged ? pattern is ListPattern list ? Row.Of(list)?.Under(judged) : null
                : pattern is TuplePattern { OpenPack: null, CorrelatedInput: null, IsFailed: false } tuple ? tuple.Elements : null;
        }

        private Pattern? Read(Pattern pattern, IMistType? constituent, Reading reading)
        {
            return pattern switch
            {
                CatchAllPattern => pattern,
                TypeTestPattern test => Read(test, constituent),
                PropertyPattern { TypeTest: { } head } property => Read(head, constituent) is { } test ? Read(property, test, reading) : null,
                PropertyPattern property => constituent is null ? Read(property, test: null, reading) : null,
                ComparisonPattern comparison => IsTarget(comparison.NarrowedType is UnknownType or TypeParameter ? comparison.Bound.Type : comparison.NarrowedType) ? pattern : null,
                NegatedPattern negated => Read(negated.Operand, constituent, reading is Reading.Judged ? reading : Reading.Exact) is { } operand ? new NegatedPattern(negated.Node, target, operand) : null,
                ConjunctionPattern conjunction => Read(conjunction, constituent, reading),
                DisjunctionPattern any => All(any.Operands.Select(operand => Read(operand, constituent, reading))) is { } operands
                    ? new DisjunctionPattern(any.Node, target, operands)
                    : null,
                _ => null,
            };
        }

        private PropertyPattern? Read(PropertyPattern property, TypeTestPattern? test, Reading reading)
        {
            var subpatterns = new List<PropertySubpattern>();

            foreach(var member in property.Subpatterns)
            {
                if(MatchedSpaces.Storage(member.Member) is not { } storage || !Members.TryGetValue(storage, out var within))
                {
                    subpatterns.Add(member);
                }
                else if(within.ReadPosition(member.Pattern, reading) is { } pattern)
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

        private ConjunctionPattern? Read(ConjunctionPattern conjunction, IMistType? constituent, Reading reading)
        {
            var operands = new List<Pattern?>();

            foreach(var operand in ConjunctionConstants.Narrowed(conjunction.Operands, tested => tested is not TypeParameter, _ => true))
            {
                operands.Add(Read(operand, constituent, reading));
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

            if(Parameter is not null && !IsOpened && !IsTarget(test.NarrowedType) && !IsParameter(test.NarrowedType))
            {
                return null;
            }

            return test.Refinement is null && Requirement.Refined(test.NarrowedType) is null
                && (IsParameter(test.NarrowedType)
                    || PatternAnalyzer.IsAlways(ConversionClassifier.Normalized(target, interner), ConversionClassifier.Normalized(test.NarrowedType, interner)))
                    ? new TypeTestPattern(test.Node, target, null)
                    : test;
        }

        private bool IsParameter(IMistType type)
        {
            return Parameter is not null && ReferenceEquals(type, Parameter);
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