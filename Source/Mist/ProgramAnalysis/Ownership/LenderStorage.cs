using System.Globalization;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.ProgramAnalysis.Ownership;

internal sealed record LenderStorage(Place Place, Expression? Receiver = null, IndexExpression? Element = null)
{
    public static LenderStorage? Of(Expression source, Func<Field, Expression, Expression?, bool>? writable = null, Expression? held = null)
    {
        var operand = Operands.Unwrapped(source);
        if(ReferenceEquals(operand, held))
        {
            return new LenderStorage(new Place(operand));
        }

        switch(operand)
        {
            case LocalReferenceExpression local:
                return new LenderStorage(new Place(local.Local));
            case ThisExpression:
                return new LenderStorage(BodyView.ThisPlace);
            case BackingFieldReferenceExpression backing:
                return new LenderStorage(backing.Property.Modifiers.IsStatic ? new Place(backing.Property) : BodyView.ThisPlace.Field(backing.Property));
            case FieldReferenceExpression named when writable?.Invoke(named.Field, named, null) != false:
                return new LenderStorage(named.Field.Modifiers.IsStatic ? new Place(named.Field) : BodyView.ThisPlace.Field(named.Field));
            case MemberAccessExpression { IsConditional: false, Member: FieldResult { Field: var field }, Receiver: var receiver } access
                when writable?.Invoke(field, access, receiver) != false:
                if(field.Modifiers.IsStatic)
                {
                    return new LenderStorage(new Place(field));
                }

                var value = OwnedTypes.IsValueHolder(receiver.Type);
                var prefix = Of(receiver, value ? writable : null, held);
                var place = LocalStoragePath.Keys(receiver.Type, field).Aggregate(prefix?.Place ?? new Place(receiver), (at, key) => at.Field(key));
                if(!value && receiver is not ThisExpression)
                {
                    return new LenderStorage(place, Receiver: receiver);
                }

                return prefix is null ? null : prefix with { Place = place };
            case IndexExpression { Indexer: null, Slice: null } item
                when Indexability.ArrayElement(item.Receiver.Type) is not null && !Indexability.IsRange(item.Index.Type):
                var array = Of(item.Receiver)?.Place ?? new Place(item.Receiver);
                return new LenderStorage(array.Field(Position(item)), Element: item);
            default:
                return null;
        }
    }

    public bool RequiresSelection => Receiver is not null || Element is not null;

    private static ElementPosition Position(IndexExpression item)
    {
        var index = Operands.Unwrapped(item.Index);
        var (fromEnd, offset) = index is UnaryExpression { OperatorKind: UnaryOperatorKind.FromEnd } end
            ? (true, Operands.Unwrapped(end.Operand))
            : (false, index);
        object key = offset switch
        {
            LocalReferenceExpression local => local.Local,
            _ when IntegralConstant.Fold(offset) is { } constant => constant,
            _ => item,
        };

        return new ElementPosition(fromEnd, key);
    }
}

internal readonly record struct ElementPosition(bool FromEnd, object Offset)
{
    public override string ToString()
    {
        var offset = Offset switch
        {
            LocalVariable local => local.Name,
            Int128 constant => constant.ToString(CultureInfo.InvariantCulture),
            _ => "...",
        };

        return FromEnd ? $"[^{offset}]" : $"[{offset}]";
    }
}