using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal sealed record TupleSlot(Expression Element, IMistType Slot, bool Free, bool Reached) : ITupleLeaf
{
    public static IReadOnlyList<(Expression Element, IMistType Slot)>? Paired(Expression value, IMistType target)
    {
        if(Normalized(target) is not ITupleType to || Normalized(value.Type) is not ITupleType from
            || from.ElementTypes.Count != to.ElementTypes.Count || from.ElementTypes.Concat(to.ElementTypes).Any(element => element is SpreadType))
        {
            return null;
        }

        return [.. to.ElementTypes.Select((slot, i) => (value is TupleLiteralExpression literal ? literal.Elements[i] : new ElementReadExpression(value.Node, from.ElementTypes[i]), slot))];
    }

    public static IEnumerable<TupleSlot> Bind(Expression value, IMistType target)
    {
        return Paired(value, target) is { } pairs ? pairs.SelectMany(pair => Bind(pair.Element, pair.Slot))
            : [new TupleSlot(value, target, ConversionClassifier.IsFree(value.Type, target, interner: null),
                UnionConversion.Reaches(value.Type, target) || ConstantConversion.Fits(value, target))];
    }

    public bool Takes(Func<Expression, IMistType, bool> satisfies)
    {
        return Free || (Reached && satisfies(Element, Slot)) ? Reached
            : Normalized(Slot) is UnionType union && union.Constituents.Any(member => Bind(Element, member).All(part => part.Takes(satisfies)));
    }

    private static IMistType Normalized(IMistType type)
    {
        return ConversionClassifier.Normalized(type, interner: null);
    }
}