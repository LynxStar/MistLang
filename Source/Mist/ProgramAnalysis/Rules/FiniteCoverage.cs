using System.Globalization;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// Each arm is a box of <see cref="Admitted"/> sets over scrutinee leaves, including nested tuple elements.
/// A witness lies outside every box. An unreadable arm ends the search with no verdict because it may
/// admit anything. A leaf with no domain accepts only a catch-all and renders as `_` in a witness; constants cover
/// nothing of one that has more values than any switch has arms, but leave a constituent of a union wider than an
/// optional unjudged.
/// A union element some arm looks into is searched once per constituent, each as a leaf of that constituent's
/// type that <see cref="ConstituentCoverage"/> reads its arms for, and renders as the constituent's name.
/// A leaf ranges over the values its refinement admits. Where that cannot be read, a constituent's leaf, and each
/// element's leaf of a tuple constituent, has no domain, and any other ranges over its unrefined type.
/// A flags enum's <see cref="MatchedValues.Rest"/> renders as `_`, and <see cref="Witness.Combined"/> names the enum
/// where the rest is what the arms leave out: no arm takes it, or one covers the witness but for it.
/// </summary>
internal static class FiniteCoverage
{
    private const int WitnessLimit = 8;
    private const int BoxLimit = 512;
    private const int CellBudget = 20_000;
    private const int SelectionLimit = 64;

    internal readonly record struct Witness(string Text, IReadOnlyList<EnumType> Combined);

    public static IReadOnlyList<string>? Missing(IMistType scrutinee, IEnumerable<Pattern> arms, TypeInterner? interner = null, bool held = false)
    {
        return Witnesses(scrutinee, arms, interner, held)?.Select(witness => witness.Text).ToList();
    }

    public static IReadOnlyList<Witness>? Witnesses(IMistType scrutinee, IEnumerable<Pattern> arms, TypeInterner? interner = null, bool held = false)
    {
        var patterns = arms.ToList();
        var selection = new Selection(interner);
        var witnesses = new List<Witness>();
        var open = false;

        do
        {
            if(Shape.Of(scrutinee, patterns, selection, held) is not { } shape || selection.Count > SelectionLimit)
            {
                return null;
            }

            if(Missing(shape, patterns) is { } found)
            {
                witnesses.AddRange(found.Where(witness => !witnesses.Exists(known => known.Text == witness.Text)));
            }
            else
            {
                open = true;
            }
        }
        while(witnesses.Count < WitnessLimit && selection.Advance());

        return witnesses.Count > 0 || !open ? witnesses : null;
    }

    private static List<Witness>? Missing(Shape shape, IReadOnlyList<Pattern> arms)
    {
        var boxes = new List<Admitted[]>();

        foreach(var arm in arms)
        {
            if(Read(arm, shape) is not { } read || boxes.Count + read.Count > BoxLimit)
            {
                return null;
            }

            boxes.AddRange(read);
        }

        var leaves = shape.Leaves().ToList();
        var cells = new List<long?[]>();
        var budget = CellBudget;

        return Search(leaves, 0, boxes, new long?[leaves.Count], cells, ref budget)
            ? [.. cells.OrderBy(cell => leaves.Where((leaf, i) => leaf.Rest is { } rest && cell[i] == rest).Any())
                .Select(cell => Describe(shape, leaves, boxes, cell))]
            : null;
    }

    /// <summary>
    /// A class, an abstract type and `unknown` each hold values of types the program never names, so no finite
    /// set of plain tests for types beneath one covers it (switch-expressions Requirement 6.4). A test whose
    /// type is not known to lie beneath stays unreadable, since it may be a base this model does not record.
    /// </summary>
    internal static bool TestsNarrower(IMistType type, Pattern pattern)
    {
        return pattern is TypeTestPattern test
            && IsOpen(type)
            && ConstituentCoverage.Of(test, type, null) == ConstituentReach.None
            && (Unaliased(type) is UnknownType || PatternAnalyzer.IsAlways(test.NarrowedType, type));
    }

    internal static bool IsUnbounded(IMistType type)
    {
        return Requirement.Refined(type) is null && MatchedValues.Domain(type) is null && !Comparability.IsIndeterminate(type)
            && (MatchedValues.Scalar(type) is not null || Requirement.Unrefined(type).FullyQualifiedName == WellKnownTypes.String.FullyQualifiedName);
    }

    internal static bool IsConstant(Pattern pattern)
    {
        return pattern is ComparisonPattern { Kind: ComparisonKind.Equal };
    }

    private static bool OnlyConstants(Pattern pattern)
    {
        return IsConstant(pattern) || (pattern is DisjunctionPattern disjunction && disjunction.Operands.All(OnlyConstants));
    }

    private static IMistType Unaliased(IMistType type)
    {
        return type is TypeAlias { AliasedType: { } aliased } ? Unaliased(aliased) : type;
    }

    private static bool IsOpen(IMistType type)
    {
        return Unaliased(type) switch
        {
            ConstructedType constructed => IsOpen(constructed.Definition),
            var held => held is UnknownType or ClassType or AbstractType,
        };
    }

    private static IReadOnlyList<Admitted[]>? Read(Pattern pattern, Shape shape)
    {
        if(shape is Leaf leaf)
        {
            return leaf.Admits(pattern) is { } values ? [[values]] : null;
        }

        var product = (Product)shape;

        switch(pattern)
        {
            case CatchAllPattern:
                return [product.Everything()];

            case TypeTestPattern { Refinement: null } test when ConversionRelation.IsIdentity(test.NarrowedType, product.Type):
                return [product.Everything()];

            case TuplePattern tuple when tuple.Elements.Count == product.Elements.Count:
                {
                    IReadOnlyList<Admitted[]> boxes = [[]];

                    for(var i = 0; i < tuple.Elements.Count; i++)
                    {
                        if(Read(tuple.Elements[i], product.Elements[i]) is not { } element)
                        {
                            return null;
                        }

                        boxes = [.. boxes.SelectMany(prefix => element.Select(suffix => (Admitted[])[.. prefix, .. suffix]))];

                        if(boxes.Count > BoxLimit)
                        {
                            return null;
                        }
                    }

                    return boxes;
                }

            case DisjunctionPattern disjunction:
                {
                    var union = new List<Admitted[]>();

                    foreach(var operand in disjunction.Operands)
                    {
                        if(Read(operand, product) is not { } read)
                        {
                            return null;
                        }

                        union.AddRange(read);
                    }

                    return union;
                }

            case ConjunctionPattern conjunction:
                {
                    IReadOnlyList<Admitted[]> meet = [product.Everything()];

                    foreach(var operand in conjunction.Operands)
                    {
                        if(Read(operand, product) is not { } read)
                        {
                            return null;
                        }

                        meet = [.. meet.SelectMany(left => read.Select(right => left.Zip(right, (mine, theirs) => mine.And(theirs)).ToArray()))];
                    }

                    return meet;
                }

            default:
                return null;
        }
    }

    private static bool Search(
        IReadOnlyList<Leaf> leaves, int depth, IReadOnlyList<Admitted[]> boxes, long?[] chosen, List<long?[]> witnesses, ref int budget)
    {
        if(boxes.Count == 0)
        {
            Uncovered(leaves, depth, chosen, witnesses);
            return true;
        }

        if(depth == leaves.Count)
        {
            return true;
        }

        foreach(var cell in leaves[depth].Cells(boxes.Select(box => box[depth])))
        {
            if(--budget < 0)
            {
                return false;
            }

            chosen[depth] = cell.Low > 0 ? cell.Low : cell.High < 0 ? cell.High : 0;

            if(!Search(leaves, depth + 1, [.. boxes.Where(box => box[depth].Contains(cell.Low))], chosen, witnesses, ref budget))
            {
                return false;
            }

            if(witnesses.Count >= WitnessLimit)
            {
                return true;
            }
        }

        return true;
    }

    private static void Uncovered(IReadOnlyList<Leaf> leaves, int depth, long?[] chosen, List<long?[]> witnesses)
    {
        Array.Fill(chosen, null, depth, leaves.Count - depth);

        if(depth == 0 && leaves.Count > 0 && leaves[0].Points() is { } points)
        {
            foreach(var point in points)
            {
                chosen[0] = point;
                witnesses.Add([.. chosen]);
            }

            return;
        }

        witnesses.Add([.. chosen]);
    }

    private static Witness Describe(Shape shape, IReadOnlyList<Leaf> leaves, IReadOnlyList<Admitted[]> boxes, long?[] cell)
    {
        var texts = new string[leaves.Count];
        var combined = new List<EnumType>();

        for(var i = 0; i < leaves.Count; i++)
        {
            if(leaves[i] is { Rest: { } rest, Flags: { } flags } && LacksRest(leaves[i], i, rest, boxes, cell))
            {
                texts[i] = "_";
                combined.Add(flags);
            }
            else
            {
                texts[i] = leaves[i].Describe(cell[i]);
            }
        }

        return new Witness(shape.Render(texts), combined);
    }

    private static bool LacksRest(Leaf leaf, int index, long rest, IReadOnlyList<Admitted[]> boxes, long?[] cell)
    {
        return boxes.Any(box => box[index].Contains(rest))
            ? cell[index] == rest && boxes.Any(box => Enumerable.Range(0, cell.Length).All(i => i == index || cell[i] is not { } value || box[i].Contains(value)))
            : cell[index] is null || cell[index] == rest || leaf.IsConstituent;
    }

    private abstract class Shape
    {
        public static Shape? Of(IMistType type, IReadOnlyList<Pattern> arms, Selection selection, bool held = false, bool element = false)
        {
            return type switch
            {
                ErrorType => null,
                TypeAlias { AliasedType: { } aliased } => Of(aliased, arms, selection, held, element),
                INamedTupleType named => Of(named.Underlying, arms, selection, held, element),
                ITupleType tuple => new Product(tuple, [.. tuple.ElementTypes.Select((part, index)
                    => Of(part, [.. At(arms, index, tuple.ElementTypes.Count)], selection, held, element: true) ?? new Leaf(part))]),
                UnionType union when arms.Any(arm => !IsWhole(arm, union)) => new Leaf(selection.Pick(union), selection, optional: OptionalUnion.IsOptional(union)),
                _ => new Leaf(type, held && !element ? selection : null, held),
            };
        }

        public static bool IsWhole(Pattern pattern, IMistType type)
        {
            return pattern is CatchAllPattern || (pattern is TypeTestPattern { Refinement: null } test && ConversionRelation.IsIdentity(test.NarrowedType, type));
        }

        private static IEnumerable<Pattern> At(IEnumerable<Pattern> arms, int index, int count)
        {
            return arms.SelectMany(arm => arm switch
            {
                TuplePattern tuple when tuple.Elements.Count == count => [tuple.Elements[index]],
                DisjunctionPattern disjunction => At(disjunction.Operands, index, count),
                ConjunctionPattern conjunction => At(conjunction.Operands, index, count),
                _ => [],
            });
        }

        public abstract IEnumerable<Leaf> Leaves();

        public abstract string Render(string[] chosen, ref int next);

        public string Render(string[] chosen)
        {
            var next = 0;
            return Render(chosen, ref next);
        }
    }

    private sealed class Selection(TypeInterner? interner)
    {
        private readonly List<int> picks = [];
        private readonly List<int> sizes = [];
        private int next;

        public TypeInterner? Interner { get; } = interner;

        public long Count => sizes.Aggregate(1L, (product, size) => Math.Min(product * size, int.MaxValue));

        public IMistType Pick(UnionType union)
        {
            if(next == picks.Count)
            {
                picks.Add(0);
                sizes.Add(union.Constituents.Count);
            }

            return union.Constituents[picks[next++]];
        }

        public bool Advance()
        {
            next = 0;

            for(var i = picks.Count - 1; i >= 0; i--)
            {
                if(++picks[i] < sizes[i])
                {
                    return true;
                }

                picks[i] = 0;
            }

            return false;
        }
    }

    private sealed class Leaf(IMistType type, Selection? selected = null, bool held = false, bool optional = false) : Shape
    {
        public IMistType Type { get; } = type;

        public Admitted? Domain { get; } = MatchedValues.Held(type)
            ?? ((held || selected is not null) && Requirement.Refined(type) is not null ? null : MatchedValues.Domain(type));

        public Admitted Everything => Domain ?? Admitted.Everything;

        public EnumType? Flags { get; } = Requirement.Unrefined(type) is EnumType { IsFlags: true } flags ? flags : null;

        public long? Rest => Flags is not null && MatchedValues.Rest(Flags) is { } rest && Domain?.Contains(rest) == true ? rest : null;

        public bool IsConstituent => selected is not null;

        private string Unsearched => IsConstituent ? TypeDisplay.Mist(Type) : "_";

        public Admitted? Admits(Pattern pattern)
        {
            if(selected is not null)
            {
                if(pattern is DisjunctionPattern disjunction)
                {
                    var joined = Admitted.Nothing;

                    foreach(var operand in disjunction.Operands)
                    {
                        if(Admits(operand) is not { } read)
                        {
                            return null;
                        }

                        joined = joined.Or(read);
                    }

                    return joined;
                }

                switch(ConstituentCoverage.Of(pattern, Type, selected.Interner))
                {
                    case ConstituentReach.Whole:
                        return Everything;

                    case ConstituentReach.None:
                        return Admitted.Nothing;
                }
            }

            if(Domain is not null)
            {
                return MatchedValues.Admits(pattern, Type);
            }

            if(IsWhole(pattern, Type))
            {
                return Admitted.Everything;
            }

            if((selected is null || optional) && OnlyConstants(pattern) && (IsUnbounded(Type) || Unaliased(Type) is UnknownType))
            {
                return Admitted.Nothing;
            }

            return TestsNarrower(Type, pattern) ? Admitted.Nothing : null;
        }

        public IEnumerable<long>? Points()
        {
            var unrefined = Requirement.Unrefined(Type);

            if(Domain is null || selected is not null || (unrefined is not EnumType && unrefined.FullyQualifiedName != WellKnownTypes.Boolean.FullyQualifiedName))
            {
                return null;
            }

            return Domain.Intervals.SelectMany(interval => Enumerable.Range(0, (int)(interval.High - interval.Low + 1)).Select(offset => interval.Low + offset));
        }

        public IEnumerable<Interval> Cells(IEnumerable<Admitted> sets)
        {
            if(Points() is { } points)
            {
                return RestFirst(points.Select(point => new Interval(point, point)));
            }

            var cuts = new SortedSet<long>();

            if(Rest is { } rest)
            {
                _ = cuts.Add(rest);
            }

            foreach(var interval in Everything.Intervals.Concat(sets.SelectMany(set => set.Intervals)))
            {
                _ = cuts.Add(interval.Low);

                if(interval.High < long.MaxValue)
                {
                    _ = cuts.Add(interval.High + 1);
                }
            }

            var edges = cuts.ToList();
            var cells = new List<Interval>();

            for(var i = 0; i < edges.Count; i++)
            {
                var high = i + 1 < edges.Count ? edges[i + 1] - 1 : long.MaxValue;
                cells.AddRange(Everything.And(Admitted.Between(edges[i], high)).Intervals);
            }

            return RestFirst(cells);
        }

        private IEnumerable<Interval> RestFirst(IEnumerable<Interval> cells)
        {
            return Rest is { } rest ? cells.OrderByDescending(cell => cell.Low == rest) : cells;
        }

        public string Describe(long? cell)
        {
            if(IsConstituent || Domain is null || cell is not { } value || value == Rest)
            {
                return Unsearched;
            }

            var unrefined = Requirement.Unrefined(Type);

            if(unrefined is EnumType enumType)
            {
                return enumType.MembersList[(int)value].Name;
            }

            if(unrefined.FullyQualifiedName == WellKnownTypes.Boolean.FullyQualifiedName)
            {
                return value == 1 ? "true" : "false";
            }

            if(unrefined.FullyQualifiedName == WellKnownTypes.Char.FullyQualifiedName)
            {
                var character = (char)value;

                return character switch
                {
                    '\'' => "'\\''",
                    '\\' => "'\\\\'",
                    >= ' ' and <= '~' => $"'{character}'",
                    _ => $"'\\u{value:X4}'",
                };
            }

            return value.ToString(CultureInfo.InvariantCulture);
        }

        public override IEnumerable<Leaf> Leaves()
        {
            yield return this;
        }

        public override string Render(string[] chosen, ref int next)
        {
            return chosen[next++];
        }
    }

    private sealed class Product(ITupleType type, IReadOnlyList<Shape> elements) : Shape
    {
        public ITupleType Type { get; } = type;

        public IReadOnlyList<Shape> Elements { get; } = elements;

        public Admitted[] Everything()
        {
            return [.. Leaves().Select(leaf => leaf.Everything)];
        }

        public override IEnumerable<Leaf> Leaves()
        {
            return Elements.SelectMany(element => element.Leaves());
        }

        public override string Render(string[] chosen, ref int next)
        {
            var parts = new List<string>();

            foreach(var element in Elements)
            {
                parts.Add(element.Render(chosen, ref next));
            }

            return $"({string.Join(", ", parts)})";
        }
    }
}