using Mist.ProgramAnalysis.Content;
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

        switch(SourcePlace.Of(operand))
        {
            case { Local: { } local }:
                return new LenderStorage(new Place(local));
            case { Self: true }:
                return new LenderStorage(BodyView.ThisPlace);
            case { Backing: { } backing }:
                return new LenderStorage(backing.Modifiers.IsStatic ? new Place(backing) : BodyView.ThisPlace.Field(backing));
            case { Field: { } named, Receiver: null } when writable?.Invoke(named, operand, null) != false:
                return new LenderStorage(named.Modifiers.IsStatic ? new Place(named) : BodyView.ThisPlace.Field(named));
            case { Conditional: false, Field: { } field, Receiver: { } receiver }
                when writable?.Invoke(field, operand, receiver) != false:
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
            case { ArrayElement: true, Index: { } item }:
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
        var position = PlaceIndex.Of(index);
        var offset = Operands.Unwrapped(position.Offset);
        object key = offset switch
        {
            LocalReferenceExpression local => local.Local,
            _ when (position with { Offset = offset }).Constant is { } constant => constant,
            _ => item,
        };

        return new ElementPosition(position.FromEnd, key);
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