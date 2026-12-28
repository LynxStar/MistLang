using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

internal enum ConstituentReach
{
    None,
    Whole,
    Read,
    Unknown,
}

// Reach is credit towards covering a constituent. A narrower plain test earns none even when
// it can match a value. Unknown must stay in the search because it could cover a missing value.
internal abstract class PatternReading(Pattern source, IMistType input)
{
    public Pattern Source { get; } = source;

    public IMistType Input { get; } = input;

    public static PatternReading Of(Pattern pattern, IMistType input)
    {
        return Read(pattern, input, arm: true);
    }

    private static PatternReading Read(Pattern pattern, IMistType input, bool arm = false)
    {
        return pattern switch
        {
            CatchAllPattern => new CatchAll(pattern, input),
            TypeTestPattern test => new TypeCheck(test, input),
            ComparisonPattern comparison => new Comparison(comparison, input),
            PropertyPattern property => new Properties(property, input, [.. property.Subpatterns.Select(member =>
                new Member(member, MatchedSpaces.Storage(member.Member), Read(member.Pattern, member.MemberType)))]),
            TuplePattern tuple => Tuple.From(tuple, input, arm),
            ListPattern list => new Sequence(list, input, Row.Of(list)),
            ConjunctionPattern every => new Intersection(every, input, [.. every.Operands.Select(operand => Read(operand, input))]),
            DisjunctionPattern any => new Choice(any, input, [.. any.Operands.Select(operand => Read(operand, input, arm))]),
            NegatedPattern negated => new Complement(pattern, input, Read(negated.Operand, input)),
            _ => new Opaque(pattern, input),
        };
    }

    public virtual TypeTestPattern? Head => null;

    public (IMistType Type, IMistType? Constituent)? Target
    {
        get
        {
            if(Input is UnknownType or TypeParameter && this is Comparison { Literal: { } literal })
            {
                return (literal.Type, null);
            }

            return Head is { Refinement: null, TestsAbsence: false, IsFailed: false, TupleSlotConstituents.Count: < 2 } head
                && Requirement.Refined(head.NarrowedType) is null ? (head.NarrowedType, head.Constituent) : null;
        }
    }

    public bool IsConstant => this is Comparison { Test.Kind: ComparisonKind.Equal };

    public bool CoversAllAt(IMistType type)
    {
        return IsIdentityOrDiscard(type) || (this is TypeCheck { Test: { Refinement: null } test }
            && ConversionClassifier.AgreesUpToProof(type, test.NarrowedType) && !SlotIdentity.Compares(type, test.NarrowedType));
    }

    public bool IsIdentityOrDiscard(IMistType type)
    {
        return this is CatchAll || (this is TypeCheck { Test: { Refinement: null } test } && ConversionRelation.IsIdentity(test.NarrowedType, type));
    }

    public IEnumerable<PatternReading> Alternatives(bool keepFailed = false)
    {
        return this is Choice any && !(keepFailed && Source.IsFailed)
            ? any.Operands.SelectMany(operand => operand.Alternatives(keepFailed))
            : [this];
    }

    public bool Covers(PatternReading later, TypeInterner interner)
    {
        if(this is TypeCheck { Test: { Refinement: null } wide } && later is TypeCheck { Test: var narrow })
        {
            return MatchedSpaces.SameConstituent(narrow.Constituent, wide.Constituent)
                && PatternAnalyzer.IsAlways(ConversionClassifier.Normalized(narrow.NarrowedType, interner), ConversionClassifier.Normalized(wide.NarrowedType, interner));
        }

        return this is CatchAll || (this is Comparison { Literal: { Value: { } first } left }
            && later is Comparison { Literal: { Value: { } second } right } && SameConstant(first, second)
            && (Requirement.Unrefined(OptionalLifting.NonVoidPortion(Input, interner)) is not (UnknownType or TypeParameter or UnionType)
                || ConversionRelation.IsIdentity(right.Type, left.Type)));
    }

    private static bool SameConstant(object first, object second)
    {
        return IntegralConstant.Of(first) is { } left && IntegralConstant.Of(second) is { } right
            ? left == right
            : Equals(first, second);
    }

    public virtual ConstituentReach Reach(IMistType constituent, TypeInterner? interner)
    {
        return ConstituentReach.Unknown;
    }

    internal sealed class Opaque(Pattern source, IMistType input) : PatternReading(source, input);

    internal sealed class Complement(Pattern source, IMistType input, PatternReading operand) : PatternReading(source, input)
    {
        public PatternReading Operand { get; } = operand;
    }

    internal sealed class CatchAll(Pattern source, IMistType input) : PatternReading(source, input)
    {
        public override ConstituentReach Reach(IMistType constituent, TypeInterner? interner)
        {
            return ConstituentReach.Whole;
        }
    }

    internal sealed class Comparison(ComparisonPattern test, IMistType input) : PatternReading(test, input)
    {
        public ComparisonPattern Test { get; } = test;

        public LiteralExpression? Literal => IsConstant ? Test.Bound as LiteralExpression : null;

        public IMistType ComparedType => Test.NarrowedType is UnknownType or TypeParameter ? Test.Bound.Type : Test.NarrowedType;

        public override ConstituentReach Reach(IMistType constituent, TypeInterner? interner)
        {
            return !OptionalUnion.IsVoid(constituent) && Comparability.Compares(Test, constituent, interner) ? ConstituentReach.Read : ConstituentReach.None;
        }
    }

    internal sealed class TypeCheck(TypeTestPattern test, IMistType input) : PatternReading(test, input)
    {
        public TypeTestPattern Test { get; } = test;

        public override TypeTestPattern Head => Test;

        public override ConstituentReach Reach(IMistType constituent, TypeInterner? interner)
        {
            return CoversType(constituent, Test) ? ConstituentReach.Whole
                : IsPlain(Test, constituent) || IsApart(Test, constituent) ? ConstituentReach.None
                : ConstituentReach.Read;
        }
    }

    internal sealed record Member(PropertySubpattern Part, object? Storage, PatternReading Value);

    internal abstract class Structure(Pattern source, IMistType input) : PatternReading(source, input)
    {
        public override ConstituentReach Reach(IMistType constituent, TypeInterner? interner)
        {
            if(Source.IsFailed)
            {
                return ConstituentReach.Unknown;
            }

            return OptionalUnion.IsVoid(constituent) && (Head is null || !CoversType(constituent, Head)) ? ConstituentReach.None : ConstituentReach.Read;
        }
    }

    internal sealed class Properties(PropertyPattern property, IMistType input, IReadOnlyList<Member> members) : Structure(property, input)
    {
        public override TypeTestPattern? Head { get; } = property.TypeTest;

        public IReadOnlyList<Member> Members { get; } = members;
    }

    internal sealed class Tuple(TuplePattern tuple, IMistType input, IReadOnlyList<PatternReading> elements, bool aligned, IMistType? selection) : Structure(tuple, input)
    {
        public IReadOnlyList<PatternReading> Elements { get; } = elements;

        public bool CanNarrow { get; } = aligned && tuple is { TestedType: null, Constituent: null, OpenPack: null, CorrelatedInput: null };

        public bool CanProject { get; } = tuple is { OpenPack: null, CorrelatedInput: null, IsFailed: false };

        public static Tuple From(TuplePattern tuple, IMistType input, bool arm)
        {
            var types = Requirement.Unrefined(tuple.Constituent ?? input) switch
            {
                INamedTupleType named => named.Underlying.ElementTypes,
                ITupleType held => held.ElementTypes,
                _ => null,
            };
            var aligned = types?.Count == tuple.Elements.Count;

            return new Tuple(tuple, input, [.. tuple.Elements.Select((element, i) => Read(element, aligned ? types![i] : element.NarrowedType))],
                aligned, arm ? tuple.Constituent : null);
        }

        public override ConstituentReach Reach(IMistType constituent, TypeInterner? interner)
        {
            if(selection is { } selected)
            {
                return ReferenceEquals(selected, constituent) || ConversionRelation.IsIdentity(selected, constituent) ? ConstituentReach.Whole : ConstituentReach.None;
            }

            return base.Reach(constituent, interner);
        }
    }

    internal sealed class Sequence(ListPattern list, IMistType input, Row? positions) : Structure(list, input)
    {
        public Row? Positions { get; } = positions;
    }

    internal sealed record Row(IReadOnlyList<PatternReading> Elements, int Prefix, bool IsOpen)
    {
        public static Row? Of(ListPattern list)
        {
            var elements = list.Elements.Where(element => !element.IsSlice).ToList();
            var slices = list.Elements.Where(element => element.IsSlice).ToList();

            return list is { IsFailed: false, Reads: null, Slice: null } && elements.TrueForAll(element => element.ScrutineeType is not null)
                && slices.Count < 2 && slices.TrueForAll(slice => slice.Subpattern is null or CatchAllPattern)
                    ? new Row([.. elements.Where(element => element.Subpattern is not null).Select(element => Read(element.Subpattern!, element.ScrutineeType!))],
                        list.Elements.TakeWhile(element => !element.IsSlice).Count(), slices.Count > 0)
                    : null;
        }

        public IReadOnlyList<PatternReading>? Under(Row judged)
        {
            var free = judged.Elements.Count - Elements.Count;
            var fits = !IsOpen ? !judged.IsOpen && free == 0
                : free >= 0 && (!judged.IsOpen || (Prefix <= judged.Prefix && Elements.Count - Prefix <= judged.Elements.Count - judged.Prefix));

            return !fits ? null
                : [
                    .. Elements.Take(Prefix),
                    .. judged.Elements.Skip(Prefix).Take(free).Select(element => new CatchAll(new CatchAllPattern(element.Source.Node, element.Input, null), element.Input)),
                    .. Elements.Skip(Prefix),
                ];
        }
    }

    internal abstract class Combination(Pattern source, IMistType input, IReadOnlyList<PatternReading> operands) : PatternReading(source, input)
    {
        public IReadOnlyList<PatternReading> Operands { get; } = operands;

        public override ConstituentReach Reach(IMistType constituent, TypeInterner? interner)
        {
            var decisive = this is Choice ? ConstituentReach.Whole : ConstituentReach.None;
            var neutral = this is Choice ? ConstituentReach.None : ConstituentReach.Whole;
            var reaches = Operands.Select(operand => operand.Reach(constituent, interner)).ToList();

            return reaches.Contains(decisive) ? decisive
                : reaches.TrueForAll(reach => reach == neutral) ? neutral
                : reaches.Contains(ConstituentReach.Unknown) ? ConstituentReach.Unknown
                : ConstituentReach.Read;
        }
    }

    internal sealed class Choice(Pattern source, IMistType input, IReadOnlyList<PatternReading> operands) : Combination(source, input, operands);

    internal sealed class Intersection(ConjunctionPattern every, IMistType input, IReadOnlyList<PatternReading> operands) : Combination(every, input, operands)
    {
        private readonly IReadOnlyList<Pattern> originals = every.Operands;

        public override TypeTestPattern? Head => Operands.FirstOrDefault()?.Head;

        public IEnumerable<PatternReading> NarrowedOperands()
        {
            var narrowed = ConjunctionConstants.Narrowed(originals, tested => tested is not TypeParameter, _ => true);
            return narrowed.Select((pattern, i) => ReferenceEquals(pattern, Operands[i].Source) ? Operands[i] : Read(pattern, Input));
        }
    }

    private static bool CoversType(IMistType constituent, TypeTestPattern test)
    {
        return !SlotIdentity.Compares(constituent, test.NarrowedType) && CoversType(constituent, test.NarrowedType);
    }

    private static bool IsPlain(TypeTestPattern test, IMistType constituent)
    {
        return test is { Refinement: null, IsFailed: false, TupleSlotConstituents.Count: 0, NarrowedType: not ErrorType }
            && Requirement.Refined(test.NarrowedType) is null
            && !Comparability.IsIndeterminate(test.NarrowedType)
            && !SlotIdentity.Compares(constituent, test.NarrowedType);
    }

    private static bool IsApart(TypeTestPattern test, IMistType constituent)
    {
        return test is { IsFailed: false, NarrowedType: not ErrorType }
            && MatchedValues.Scalar(constituent) is not null
            && !Comparability.IsIndeterminate(constituent)
            && !Comparability.IsIndeterminate(test.NarrowedType)
            && !PatternAnalyzer.IsAlways(Requirement.Unrefined(constituent), Requirement.Unrefined(test.NarrowedType));
    }

    private static bool CoversType(IMistType constituent, IMistType tested)
    {
        if(ReferenceEquals(constituent, tested) || ConversionRelation.IsIdentity(constituent, tested)
            || (tested is UnionType payload && payload.Constituents.Any(part => ReferenceEquals(part, constituent))))
        {
            return true;
        }

        if(!PatternAnalyzer.IsAlways(Requirement.Unrefined(constituent), Requirement.Unrefined(tested)))
        {
            return false;
        }

        return Requirement.Refined(tested) is null
            || (Requirement.OfType(tested) is { Bounds.Length: 0 } target
                && Requirement.OfType(constituent) is { Bounds.Length: 0 } source
                && source.Values.IsSubsetOf(target.Values));
    }
}