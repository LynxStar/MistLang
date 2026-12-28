using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// What the elements of tuple literals are judged against: <see cref="Owed"/> are the slots each must satisfy, and
/// <see cref="Contested"/> the refined slots that only decide which tuple of a union its literal enters
/// (<see cref="TupleEntry"/>). <see cref="Entries"/> are the tuples entering a union, literal or not. <see cref="Stored"/>
/// are the elements C# converts by itself, each with the value whose evaluation it is judged at.
/// </summary>
internal sealed record TupleRefinementSites(
    ILookup<Expression, IMistType> Owed, ILookup<Expression, IMistType> Contested, IReadOnlyList<TupleChoices> Entries,
    ILookup<Expression, (Expression Element, UnionType Slot)> Stored)
{
    public static TupleRefinementSites Of(AnalysisContext context)
    {
        var interner = context.Model.TypeInterner;
        var targets = context.Nodes.SelectMany(node => ValueTargets.Of(node, interner))
            .Concat(context.Types.SelectMany(type => ValueTargets.Declared(type, interner)))
            .Concat(context.Extensions.SelectMany(ValueTargets.Getters));

        var conversions = context.Nodes.SelectMany(node => Converted(context, node));

        var deconstructed = context.Nodes.OfType<TupleDeconstructionStatement>()
            .Where(deconstruction => deconstruction.Initializer is TupleLiteralExpression literal && literal.Elements.Count == deconstruction.Targets.Count)
            .SelectMany(deconstruction => ((TupleLiteralExpression)deconstruction.Initializer).Elements.Zip(deconstruction.Targets))
            .Where(pair => !PlainConstituent.Takes(pair.Second.Type, pair.First, PlainEntry.Factory))
            .SelectMany(pair => Slot(pair.First, pair.Second.Type, interner));

        var values = targets.Select(target => (target.Value, target.To)).Concat(conversions).ToList();
        var replayed = context.Nodes.SelectMany(node => Replayed(context.Graphs.Compounds, node, interner)).ToList();
        var entries = values.SelectMany(site => Entering(site.Value, site.To, interner))
            .Concat(replayed.SelectMany(site => Entering(site.Value, site.To, interner)
                .Where(entry => !ReferenceEquals(entry.Value, site.Value)))).ToList();

        return new TupleRefinementSites(
            ByElement(values.SelectMany(site => Of(site.Value, site.To, interner))
                .Concat(replayed.SelectMany(site => Of(site.Value, site.To, interner))).Concat(deconstructed)),
            ByElement(entries.SelectMany(TupleEntry.Unproven)), entries,
            values.Where(site => site.Value is not null).Select(site => (At: site.Value!, Value: site.Value!, site.To))
                .Concat(context.Nodes.SelectMany(node => Read(context.Graphs.Compounds, node, interner)))
                .SelectMany(site => Elements(site.Value, site.To, interner).Select(part => (site.At, Part: part)))
                .ToLookup(site => site.At, site => site.Part, (IEqualityComparer<Expression>)ReferenceEqualityComparer.Instance));
    }

    public static IEnumerable<(Expression? Value, IMistType To)> Converted(AnalysisContext context, object node)
    {
        return node switch
        {
            CastExpression cast when CastAnalyzer.Converts(context, cast) => [(cast.Operand, cast.ParameterType ?? cast.TargetType)],
            AsExpression { Kind: AsConversionKind.Widening } converted => [(converted.Operand, converted.TargetType)],
            ImplicitConversionExpression { ParameterType: { } parameter } conversion => [(conversion.Operand, parameter)],
            ResultConstructionExpression { Payload: { } payload } result when ResultTypes.Of(result.Type) is { } cases => [(payload, cases.PayloadType(result.Case))],
            _ => [],
        };
    }

    public static IEnumerable<(Expression Value, IMistType Target, IReadOnlyList<IMistType> Tuples)> Ambiguous(
        Expression value, IMistType target, TypeInterner interner, bool byBase = false)
    {
        var (entering, slot) = Present(value, target, interner);
        return TupleEntry.Rivals(interner.Emitted, entering, slot, byBase) is { Count: > 0 } rivals ? [(entering, slot, rivals)]
            : TupleEntry.Elements(interner.Emitted.Unions, entering, slot).SelectMany(pair => Ambiguous(pair.Element, pair.Slot, interner, byBase));
    }

    /// <summary>
    /// Whether each part of a value enters its slot by itself. C# converts an <c>int</c> to neither constituent of
    /// <c>float | decimal</c>, though both take one, so such a part needs another type before it can enter.
    /// </summary>
    public static bool Enters(Expression value, IMistType target, TypeInterner? interner)
    {
        var (entering, slot) = Present(value, target, interner);
        return TupleEntry.Elements(interner?.Emitted.Unions, entering, slot) is { Count: > 0 } parts
            ? parts.All(part => Enters(part.Element, part.Slot, interner))
            : ConversionClassifier.Normalized(slot, interner) is not UnionType union || PlainConstituent.EntersAlone(entering, union);
    }

    public bool Judges(Expression element)
    {
        return Owed.Contains(element) || Contested.Contains(element) || Stored.Contains(element);
    }

    private static ILookup<Expression, IMistType> ByElement(IEnumerable<(Expression Element, IMistType Target)> sites)
    {
        return sites.ToLookup(site => site.Element, site => site.Target, (IEqualityComparer<Expression>)ReferenceEqualityComparer.Instance);
    }

    // The proving replay judges these against the union they enter, and leaves the tuples nested in them.
    private static IEnumerable<(Expression Value, IMistType To)> Replayed(CompoundAssignments compounds, object node, TypeInterner interner)
    {
        return node switch
        {
            ForEachStatement or TupleDeconstructionStatement => ValueTargets.Of(node, interner).Where(target => target.Value is null)
                .Select(target => ((Expression)new ElementReadExpression(target.About[0].Node, target.From), target.To)),
            BinaryExpression { Operator.Modifiers.IsIntrinsic: false } operation => Operands(operation),
            CompoundAssignmentExpression { Operator.Modifiers.IsIntrinsic: false } compound => Operands((BinaryExpression)compounds.LongForm(compound).Value),
            _ => [],
        };
    }

    private static IEnumerable<(Expression Value, IMistType To)> Operands(BinaryExpression operation)
    {
        return operation.ParameterTypes is [var left, var right] ? [(operation.Left, left), (operation.Right, right)] : [];
    }

    private static IEnumerable<(Expression At, Expression Value, IMistType To)> Read(CompoundAssignments compounds, object node, TypeInterner interner)
    {
        return node switch
        {
            TupleDeconstructionStatement { Initializer: not TupleLiteralExpression } parts => TupleStorage.PositionalFields(parts.Initializer.Type)
                .Zip(parts.Targets, parts.ElementConversions).Where(part => part.Third is null)
                .Select(part => (parts.Initializer, (Expression)Projected(parts.Initializer, part.First), part.Second.Type)),
            ForEachStatement loop => Replayed(compounds, node, interner).Select(site => (loop.Collection, site.Value, site.To)),
            _ => Replayed(compounds, node, interner).Select(site => (site.Value, site.Value, site.To)),
        };
    }

    private static IEnumerable<(Expression Element, UnionType Slot)> Elements(Expression value, IMistType target, TypeInterner interner)
    {
        var (entering, slot) = Present(value, target, interner);
        var fields = TupleStorage.PositionalFields(entering.Type);

        foreach(var (pair, i) in TupleEntry.Elements(interner.Emitted.Unions, entering, slot).Select((pair, i) => (pair, i)))
        {
            var element = pair.Element is ElementReadExpression && i < fields.Count ? Projected(entering, fields[i]) : pair.Element;
            var taken = ConversionClassifier.Normalized(pair.Slot, interner);
            var read = PlainConstituent.Present(element, taken) is var (_, payload) ? new ElementReadExpression(value.Node, payload) : element;

            if(pair.Element is ElementReadExpression && taken is UnionType union && Owes(read, union))
            {
                yield return (read, union);
            }

            foreach(var nested in Elements(element, taken, interner))
            {
                yield return nested;
            }
        }
    }

    private static bool Owes(Expression element, UnionType slot)
    {
        var refined = slot.Constituents.Where(constituent => Requirement.Refined(constituent) is not null && UnionConversion.Reaches(element.Type, constituent)).ToList();
        return refined.Count > 0 && !refined.Exists(constituent => RefinementDecision.Satisfies(element, constituent))
            && PlainConstituent.Admits(slot, element, PlainEntry.Conversion).Selected is null;
    }

    private static MemberAccessExpression Projected(Expression tuple, Field field)
    {
        return new MemberAccessExpression(tuple.Node, tuple, field.Name, field.Type, member: new FieldResult(field, field.DeclaringType ?? tuple.Type, []));
    }

    private static (Expression Value, IMistType Slot) Present(Expression value, IMistType target, TypeInterner? interner)
    {
        var slot = ConversionClassifier.Normalized(target, interner);
        var wanted = OptionalUnion.InnerType(slot);
        var payload = PlainConstituent.Present(value, slot)?.Payload
            ?? (wanted is null ? null : OptionalUnion.InnerType(ConversionClassifier.Normalized(value.Type, interner)));

        return (payload is null ? value : new ElementReadExpression(value.Node, payload), wanted ?? slot);
    }

    private static IEnumerable<TupleChoices> Entering(Expression? value, IMistType target, TypeInterner interner)
    {
        if(value is null)
        {
            yield break;
        }

        var (entering, slot) = Present(value, target, interner);

        if(TupleEntry.HoldsRefinedSlot(ConversionClassifier.Normalized(target, interner)) && TupleEntry.Choices(interner.Emitted.Unions, entering, target) is { } choices)
        {
            yield return choices;
        }

        foreach(var (element, nested) in TupleEntry.Elements(interner.Emitted.Unions, entering, slot))
        {
            foreach(var entry in Entering(element, nested, interner))
            {
                yield return entry;
            }
        }
    }

    public static IEnumerable<(Expression Element, IMistType Target)> Of(Expression? value, IMistType target, TypeInterner interner)
    {
        if(value is not TupleLiteralExpression literal || TupleEntry.Entered(interner.Emitted.Unions, literal, target) is not { } entered
            || TupleLiteralConversion.Slots(literal, entered, interner) is not { } slots)
        {
            yield break;
        }

        for(var i = 0; i < slots.Count; i++)
        {
            var element = literal.Elements[i];
            var slot = slots[i];

            foreach(var own in Slot(element, slot, interner))
            {
                yield return own;
            }

            foreach(var nested in Of(element, slot, interner))
            {
                yield return nested;
            }
        }
    }

    private static IEnumerable<(Expression Element, IMistType Target)> Slot(Expression element, IMistType slot, TypeInterner interner)
    {
        var target = ConversionClassifier.Normalized(slot, interner);
        if(target is UnionType union && union.Constituents.Any(constituent => Requirement.Refined(constituent) is not null)
            && PlainConstituent.Present(element, target) is not null)
        {
            return [(element, target)];
        }

        return TupleLiteralConversion.RefinementTarget(element, slot, interner) is { } refined ? [(element, refined)] : [];
    }
}