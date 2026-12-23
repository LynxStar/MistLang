using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// What the elements of tuple literals are judged against: <see cref="Owed"/> are the slots each must satisfy, and
/// <see cref="Contested"/> the refined slots that only decide which tuple of a union its literal enters
/// (<see cref="TupleEntry"/>). <see cref="Entries"/> are the tuples entering a union, literal or not.
/// </summary>
internal sealed record TupleRefinementSites(
    ILookup<Expression, IMistType> Owed, ILookup<Expression, IMistType> Contested, IReadOnlyList<(Expression Value, IMistType Target)> Entries)
{
    public static TupleRefinementSites Of(AnalysisContext context)
    {
        var interner = context.Model.TypeInterner;
        var targets = context.Nodes.SelectMany(node => ValueTargets.Of(node, interner))
            .Concat(context.Types.SelectMany(type => ValueTargets.Declared(type, interner)))
            .Concat(context.Extensions.SelectMany(ValueTargets.Getters));

        var conversions = context.Nodes.SelectMany(node => (IEnumerable<(Expression? Value, IMistType To)>)(node switch
        {
            CastExpression cast when CastAnalyzer.Converts(context, cast) => [(cast.Operand, cast.ParameterType ?? cast.TargetType)],
            AsExpression { Kind: AsConversionKind.Widening } converted => [(converted.Operand, converted.TargetType)],
            ImplicitConversionExpression { ParameterType: { } parameter } conversion => [(conversion.Operand, parameter)],
            ResultConstructionExpression { Payload: { } payload } result when ResultTypes.Of(result.Type) is { } cases => [(payload, cases.PayloadType(result.Case))],
            _ => [],
        }));

        var deconstructed = context.Nodes.OfType<TupleDeconstructionStatement>()
            .Where(deconstruction => deconstruction.Initializer is TupleLiteralExpression literal && literal.Elements.Count == deconstruction.Targets.Count)
            .SelectMany(deconstruction => ((TupleLiteralExpression)deconstruction.Initializer).Elements.Zip(deconstruction.Targets))
            .Where(pair => !PlainConstituent.Takes(pair.Second.Type, pair.First, PlainEntry.Factory))
            .SelectMany(pair => Slot(pair.First, pair.Second.Type, interner));

        var values = targets.Select(target => (target.Value, target.To)).Concat(conversions).ToList();
        var replayed = context.Nodes.SelectMany(node => Replayed(node, interner)).ToList();
        var entries = values.SelectMany(site => Entering(site.Value, site.To, interner))
            .Concat(replayed.SelectMany(site => Entering(site.Value, site.To, interner)
                .Where(entry => !ReferenceEquals(entry.Value, site.Value)))).ToList();

        return new TupleRefinementSites(
            ByElement(values.SelectMany(site => Of(site.Value, site.To, interner))
                .Concat(replayed.SelectMany(site => Of(site.Value, site.To, interner))).Concat(deconstructed)),
            ByElement(entries.SelectMany(entry => TupleEntry.Unproven(entry.Value, entry.Target))), entries);
    }

    public bool Judges(Expression element)
    {
        return Owed.Contains(element) || Contested.Contains(element);
    }

    private static ILookup<Expression, IMistType> ByElement(IEnumerable<(Expression Element, IMistType Target)> sites)
    {
        return sites.ToLookup(site => site.Element, site => site.Target, (IEqualityComparer<Expression>)ReferenceEqualityComparer.Instance);
    }

    // The proving replay judges these against the union they enter, and leaves the tuples nested in them.
    private static IEnumerable<(Expression Value, IMistType To)> Replayed(object node, TypeInterner interner)
    {
        return node switch
        {
            ForEachStatement or TupleDeconstructionStatement => ValueTargets.Of(node, interner).Where(target => target.Value is null)
                .Select(target => ((Expression)new ElementReadExpression(target.About[0].Node, target.From), target.To)),
            BinaryExpression { Operator.Modifiers.IsIntrinsic: false } operation => Operands(operation),
            CompoundAssignmentExpression { Operator.Modifiers.IsIntrinsic: false } compound => Operands((BinaryExpression)CompoundAssignments.LongForm(compound).Value),
            _ => [],
        };
    }

    private static IEnumerable<(Expression Value, IMistType To)> Operands(BinaryExpression operation)
    {
        return operation.ParameterTypes is [var left, var right] ? [(operation.Left, left), (operation.Right, right)] : [];
    }

    private static IEnumerable<(Expression Value, IMistType Target)> Entering(Expression? value, IMistType target, TypeInterner interner)
    {
        if(value is null)
        {
            yield break;
        }

        var slot = ConversionClassifier.Normalized(target, interner);
        var wanted = OptionalUnion.InnerType(slot);
        var payload = PlainConstituent.Present(value, slot)?.Payload
            ?? (wanted is null ? null : OptionalUnion.InnerType(ConversionClassifier.Normalized(value.Type, interner)));
        var entering = payload is null ? value : new ElementReadExpression(value.Node, payload);

        if(TupleEntry.HoldsRefinedSlot(slot))
        {
            yield return (entering, target);
        }

        foreach(var (element, nested) in TupleEntry.Elements(entering, wanted ?? slot))
        {
            foreach(var entry in Entering(element, nested, interner))
            {
                yield return entry;
            }
        }
    }

    public static IEnumerable<(Expression Element, IMistType Target)> Of(Expression? value, IMistType target, TypeInterner interner)
    {
        if(value is not TupleLiteralExpression literal || TupleEntry.Entered(literal, target) is not { } entered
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