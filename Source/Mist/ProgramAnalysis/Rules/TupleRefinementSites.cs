using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

internal static class TupleRefinementSites
{
    public static ILookup<Expression, IMistType> Of(AnalysisContext context)
    {
        var interner = context.Model.TypeInterner;
        var targets = context.Nodes.SelectMany(node => ValueTargets.Of(node, interner))
            .Concat(context.Types.SelectMany(type => ValueTargets.Declared(type, interner)))
            .Concat(context.Extensions.SelectMany(ValueTargets.Getters));

        var conversions = context.Nodes.SelectMany(node => node switch
        {
            CastExpression { Operand: TupleLiteralExpression operand } cast when CastAnalyzer.Converts(context, cast)
                => Of(operand, cast.ParameterType ?? cast.TargetType, interner),
            ImplicitConversionExpression { Operand: TupleLiteralExpression operand, ParameterType: { } parameter }
                => Of(operand, parameter, interner),
            ResultConstructionExpression { Payload: TupleLiteralExpression payload } result when ResultTypes.Of(result.Type) is { } cases
                => Of(payload, cases.PayloadType(result.Case), interner),
            TupleDeconstructionStatement { Initializer: TupleLiteralExpression literal } deconstruction when literal.Elements.Count == deconstruction.Targets.Count
                => literal.Elements.Zip(deconstruction.Targets).Where(pair => !PlainConstituent.Takes(pair.Second.Type, pair.First, PlainEntry.Factory))
                    .SelectMany(pair => Slot(pair.First, pair.Second.Type, interner)),
            _ => [],
        });

        return targets.SelectMany(target => Of(target.Value, target.To, interner)).Concat(conversions)
            .ToLookup(site => site.Element, site => site.Target, (IEqualityComparer<Expression>)ReferenceEqualityComparer.Instance);
    }

    public static IEnumerable<(Expression Element, IMistType Target)> Of(Expression? value, IMistType target, TypeInterner interner)
    {
        if(value is not TupleLiteralExpression literal
            || TupleLiteralConversion.Slots(literal, literal.UnionEntry?.Constituent ?? target, interner) is not { } slots)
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