using Mist.ProgramAnalysis;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

/// <summary>
/// A spread whose operand names storage through something computed, as <c>items[Next()]...</c> does, lends that storage
/// to a slot that borrows it, just as its elements written out would (variadics Requirement 8.2). What is computed on the
/// way to the storage is kept, not the tuple found there. Only the chosen overload says which slots borrow, and a call
/// where none does keeps the tuple as it was read, so nothing that runs between two of its elements can change it.
/// </summary>
internal static class SpreadPlaces
{
    public static IReadOnlyList<Expression> Lent(IReadOnlyList<Expression> arguments, IReadOnlyList<Parameter> parameters)
    {
        var places = new Dictionary<SpreadSourceExpression, (Expression First, Expression Later)>(ReferenceEqualityComparer.Instance);
        for(var i = 0; i < arguments.Count; i++)
        {
            if(SourceOf(arguments[i]) is { } source && !places.ContainsKey(source)
                && LendingConvention.LendsStorage(parameters[ValuePack.SlotOf(parameters, arguments.Count, i)], arguments[i].Type)
                && PlacesOf(source) is { } found)
            {
                places.Add(source, found);
            }
        }

        return places.Count == 0 ? arguments : [.. arguments.Select(argument => Placed(argument, places))];
    }

    private static Expression Placed(Expression argument, Dictionary<SpreadSourceExpression, (Expression First, Expression Later)> places)
    {
        return SourceOf(argument) is { } source && places.TryGetValue(source, out var place)
            ? Through((MemberAccessExpression)argument, ((MemberAccessExpression)argument).Receiver is SpreadSourceExpression ? place.First : place.Later)
            : argument;
    }

    private static SpreadSourceExpression? SourceOf(Expression argument)
    {
        return (argument as MemberAccessExpression)?.Receiver switch
        {
            SpreadSourceExpression source => source,
            SpreadSourceReadExpression read => read.Source,
            _ => null,
        };
    }

    private static (Expression First, Expression Later)? PlacesOf(SpreadSourceExpression source)
    {
        var kept = new Dictionary<Expression, SpreadSourceExpression>(ReferenceEqualityComparer.Instance);
        return Place(source.Operand, operand => kept[operand] = new SpreadSourceExpression(operand.Node, operand), repeated: false) is { } first
            ? (first, Place(source.Operand, operand => new SpreadSourceReadExpression(operand.Node, kept[operand]), repeated: true)!)
            : null;
    }

    private static Expression? Place(Expression operand, Func<Expression, Expression> keep, bool repeated)
    {
        switch(operand)
        {
            case IndexExpression { Indexer: null, FromEnd: null, Slice: null, Captures.Count: 0 } element
                when Indexability.ArrayElement(element.Receiver.Type) is not null && !Indexability.IsRange(element.Index.Type):
                return new IndexExpression(element.Node, Once(element.Receiver, keep), Once(element.Index, keep), element.Type)
                {
                    ParameterType = element.ParameterType,
                    ReceiverPath = element.ReceiverPath,
                    IsRepeated = repeated,
                };

            case MemberAccessExpression { Member: FieldResult { Field.Modifiers.IsStatic: false }, IsConditional: false, IsFailed: false, Captures.Count: 0 } access:
                var holder = OwnedTypes.IsValueHolder(access.Receiver.Type) ? Place(access.Receiver, keep, repeated) : Once(access.Receiver, keep);
                return holder is null ? null : Through(access, holder);

            default:
                return null;
        }
    }

    private static Expression Once(Expression operand, Func<Expression, Expression> keep)
    {
        return IsSteady(operand) ? operand : keep(operand);
    }

    private static bool IsSteady(Expression operand)
    {
        return operand is LiteralExpression or ThisExpression or LocalReferenceExpression { Local.IsRef: false }
            || (operand is UnaryExpression { OperatorKind: UnaryOperatorKind.FromEnd, Operand: var offset } && IsSteady(offset));
    }

    private static MemberAccessExpression Through(MemberAccessExpression access, Expression receiver)
    {
        return new MemberAccessExpression(access.Node, receiver, access.MemberName, access.Type, access.TypeArguments, member: access.Member)
        {
            BoundReceiverType = access.BoundReceiverType,
        };
    }
}