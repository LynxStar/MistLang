using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;
using static Mist.ProgramAnalysis.Rules.PatternReading;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// Judges an arm against the values of the type its own head tests, where the switch input is wider than that type
/// (a base class, <c>unknown</c>, a union constituent) and <see cref="MatchedSpaces"/> cannot state the arm over it.
/// A tuple or list arm is judged with each of its positions narrowed so, and a property arm with each member it tests.
/// An earlier arm counts only where it tests the same constituent, and only for the part that can be read exactly.
/// Over a type parameter, a constant is judged within its own type and a test within the type it names, which holds
/// whatever the parameter is closed with. A test for void is not judged there, since a test of the parameter itself
/// does not match the void of an optional closing. Each is a pass of its own: narrowing more positions can leave an earlier arm
/// unreadable.
/// </summary>
internal static class NarrowedArms
{
    public static bool Covered(IReadOnlyList<PatternReading> earlier, PatternReading later, TypeInterner interner)
    {
        return later.Alternatives(keepFailed: true).All(arm => !arm.Source.IsFailed &&
            Enum.GetValues<Judged>().Any(judged => Covered(earlier, arm, Narrowed(arm, new Pass(judged, interner)))));
    }

    private static bool Covered(IReadOnlyList<PatternReading> earlier, PatternReading later, Within? within)
    {
        return within is not null && MatchedValues.Covered(
            earlier.SelectMany(arm => arm.Alternatives()).Select(pattern => within.Project(pattern, Reading.Covering)).OfType<Pattern>(),
            within.Project(later, Reading.Judged) ?? later.Source, within.Target);
    }

    private static Within? Narrowed(PatternReading later, Pass pass)
    {
        if(later is PatternReading.Tuple { CanNarrow: true } tuple)
        {
            return Narrowed(tuple.Elements, pass);
        }

        if(later is Sequence sequence && pass.Judged is not Judged.Constants)
        {
            return sequence.Positions is { } row ? Narrowed(row.Elements, pass, row) : null;
        }

        var input = later.Input;

        if(input is TypeParameter parameter)
        {
            if(pass.Judged is Judged.KnownTypes || (pass.Judged is Judged.Constants && later is not Comparison)
                || later.Target is not var (named, _) || named is UnionType or UnknownType or ErrorType || OptionalUnion.IsVoid(named))
            {
                return null;
            }

            return new Within(named, null, pass.Interner) { Members = Members(later, pass), Parameter = parameter, IsOpened = pass.Judged is Judged.OpenTypes };
        }

        var members = Members(later, pass);

        return later.Target is var (target, constituent) && !ReferenceEquals(target, input) && target is not (UnionType or UnknownType or ErrorType)
            ? new Within(target, constituent, pass.Interner) { Members = members }
            : members.Count > 0 ? new Within(input, null, pass.Interner) { Members = members } : null;
    }

    private static Dictionary<object, Within> Members(PatternReading later, Pass pass)
    {
        var members = new Dictionary<object, Within>(ReferenceEqualityComparer.Instance);

        foreach(var member in Subpatterns(later, pass))
        {
            if(member.Storage is { } storage && Narrowed(member, pass) is { } within)
            {
                _ = members.TryAdd(storage, within);
            }
        }

        return members;
    }

    private static Within? Narrowed(Member member, Pass pass)
    {
        return pass.Judged is not Judged.Constants || member.Value.Input is TypeParameter ? Narrowed(member.Value, pass)
            : Members(member.Value, pass) is { Count: > 0 } members ? new Within(member.Value.Input, null, pass.Interner) { Members = members }
            : null;
    }

    private static IEnumerable<Member> Subpatterns(PatternReading pattern, Pass pass)
    {
        return pattern switch
        {
            Properties property => property.Members,
            Intersection every when pass.Judged is not Judged.Constants => every.Operands.SelectMany(operand => Subpatterns(operand, pass)),
            _ => [],
        };
    }

    private static Within? Narrowed(IReadOnlyList<PatternReading> elements, Pass pass, Row? row = null)
    {
        var positions = elements.Select(element => (Within: Narrowed(element, pass), Type: element.Input)).ToList();

        return positions.TrueForAll(position => position.Within is null)
            ? null
            : new Within(new TupleType([.. positions.Select(position => position.Within?.Target ?? position.Type)]), null, pass.Interner)
            {
                Positions = [.. positions.Select(position => position.Within ?? new Within(position.Type, null, pass.Interner) { IsWhole = true })],
                Row = row,
            };
    }

    private enum Judged
    {
        Constants,
        KnownTypes,
        OpenTypes,
    }

    private sealed record Pass(Judged Judged, TypeInterner Interner);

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

        public Pattern? Project(PatternReading pattern, Reading reading)
        {
            return IsWhole ? target is TypeParameter && pattern is not CatchAll && reading is not Reading.Judged ? null : pattern.Source
                : Positions is { } positions ? Project(pattern, positions, reading)
                : Project(pattern, tested, reading);
        }

        private Pattern? ProjectPosition(PatternReading pattern, Reading reading)
        {
            return IsWhole || reading is not Reading.Covering || pattern is not Choice ? Project(pattern, reading)
                : pattern.Alternatives().Select(each => Project(each, reading)).OfType<Pattern>().Where(IsReadable).ToList() is { Count: > 0 } read
                    ? new DisjunctionPattern(pattern.Source.Node, target, read)
                    : null;
        }

        private bool IsReadable(Pattern pattern)
        {
            return MatchedValues.Covered([pattern], pattern, target);
        }

        private Pattern? Project(PatternReading pattern, IReadOnlyList<Within> positions, Reading reading)
        {
            return pattern is CatchAll ? pattern.Source
                : ElementsOf(pattern) is { } matched && matched.Count == positions.Count
                    && All(matched.Zip(positions, (element, position) => position.ProjectPosition(element, reading))) is { } elements
                        ? new TuplePattern(pattern.Source.Node, elements, target, null, null)
                        : null;
        }

        private IReadOnlyList<PatternReading>? ElementsOf(PatternReading pattern)
        {
            return Row is { } judged ? (pattern as Sequence)?.Positions?.Under(judged)
                : pattern is PatternReading.Tuple { CanProject: true } tuple ? tuple.Elements : null;
        }

        private Pattern? Project(PatternReading pattern, IMistType? constituent, Reading reading)
        {
            return pattern switch
            {
                CatchAll => pattern.Source,
                TypeCheck check => Project(check.Test, constituent),
                Properties { Head: { } head } property => Project(head, constituent) is { } test ? Project(property, test, reading) : null,
                Properties property => constituent is null ? Project(property, test: null, reading) : null,
                Comparison comparison => IsTarget(comparison.ComparedType) ? pattern.Source : null,
                Complement negated => Project(negated.Operand, constituent, reading is Reading.Judged ? reading : Reading.Exact) is { } operand
                    ? new NegatedPattern(pattern.Source.Node, target, operand) : null,
                Intersection conjunction => Project(conjunction, constituent, reading),
                Choice any => All(any.Operands.Select(operand => Project(operand, constituent, reading))) is { } operands
                    ? new DisjunctionPattern(pattern.Source.Node, target, operands)
                    : null,
                _ => null,
            };
        }

        private PropertyPattern? Project(Properties property, TypeTestPattern? test, Reading reading)
        {
            var subpatterns = new List<PropertySubpattern>();

            foreach(var member in property.Members)
            {
                if(member.Storage is not { } storage || !Members.TryGetValue(storage, out var within))
                {
                    subpatterns.Add(member.Part);
                }
                else if(within.ProjectPosition(member.Value, reading) is { } pattern)
                {
                    subpatterns.Add(member.Part with { Pattern = pattern, MemberType = within.Target });
                }
                else
                {
                    return null;
                }
            }

            var source = property.Source;
            return new PropertyPattern(source.Node, test is null ? source.NarrowedType : target, subpatterns, null, test) { IsFailed = source.IsFailed };
        }

        private ConjunctionPattern? Project(Intersection conjunction, IMistType? constituent, Reading reading)
        {
            var operands = new List<Pattern?>();

            foreach(var operand in conjunction.NarrowedOperands())
            {
                operands.Add(Project(operand, constituent, reading));
                constituent = operand.Head is null ? constituent : null;
            }

            return All(operands) is { } read ? new ConjunctionPattern(conjunction.Source.Node, target, read) : null;
        }

        private TypeTestPattern? Project(TypeTestPattern test, IMistType? constituent)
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