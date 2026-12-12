using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;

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

            if(TupleLiteralConversion.RefinementTarget(element, slot, interner) is { } refined)
            {
                yield return (element, refined);
            }

            foreach(var nested in Of(element, slot, interner))
            {
                yield return nested;
            }
        }
    }
}