using System.Collections.Immutable;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Storm.Runtime;

namespace Mist.ProgramAnalysis.Content;

internal static class PlacePaths
{
    public static (IMistType? Type, SyntaxNode? Site) Declaration(Expression target)
    {
        return SourcePlace.Of(target) switch
        {
            { Field: { } field } => (field.Type, field.DeclarationNode),
            { Property: { } property } => (property.Type, property.DeclarationNode),
            { Indexer: { } indexer } => (indexer.Type, indexer.DeclarationNode),
            { Local: { } local, Site: LocalReferenceExpression reference } => (local.Type, SlotIdentity.LocalSite(reference)),
            _ => default,
        };
    }

    public static ValuePath ValueFields(Expression place)
    {
        var fields = new List<MemberAccessExpression>();
        var at = Operands.Unwrapped(place);

        while(SourcePlace.Of(at) is { Conditional: false, InstanceField: { } holder, Site: MemberAccessExpression access })
        {
            fields.Insert(0, access);
            at = Operands.Unwrapped(holder);

            if(!OwnedTypes.IsValueHolder(holder.Type))
            {
                break;
            }
        }

        return new ValuePath(at, fields);
    }

    public static SourcePlace ExchangeRoot(Expression operand)
    {
        var place = SourcePlace.Of(operand);
        while((place.Field is not null || place.IntrinsicElement) && place.Receiver is { } receiver)
        {
            place = SourcePlace.Of(receiver);
        }

        return place;
    }

    public static IEnumerable<(SourcePlace Hop, Expression Receiver)> ExchangeHops(Expression operand)
    {
        var current = SourcePlace.Normalized(operand);
        while(current.Site is MemberAccessExpression or IndexExpression && current.Receiver is { } receiver)
        {
            yield return (current, receiver);
            current = SourcePlace.Normalized(receiver);
        }
    }

    public static Expression Selection(Expression expression, Func<Field, bool> holds, Func<LocalVariable, bool> tracked)
    {
        var unwrapped = Operands.Unwrapped(expression);

        if(unwrapped is not (SwitchExpression or CoalesceExpression))
        {
            return unwrapped;
        }

        var leaves = Operands.Selected(unwrapped).ToList();
        var places = leaves.Select(leaf => PlaceOf(leaf, holds, tracked)).ToList();

        return places is [{ } first, ..] && places.All(place => place is { } named && Same(named, first)) ? leaves[0] : unwrapped;
    }

    private static (LocalVariable Root, ImmutableArray<Field> Path)? PlaceOf(Expression expression, Func<Field, bool> holds, Func<LocalVariable, bool> tracked)
    {
        return SourcePlace.Of(Selection(expression, holds, tracked)) switch
        {
            { Site: ResultIdentityExpression identity } => PlaceOf(identity.Operand, holds, tracked),
            { Local: { } local } => (local, []),
            { Receiver: { } receiver, Field: { } field }
                when holds(field) && PlaceOf(receiver, holds, tracked) is { } holder && (tracked(holder.Root) || holder.Root.InfersOwnership)
                    => (holder.Root, holder.Path.Add(field)),
            _ => null,
        };
    }

    private static bool Same((LocalVariable Root, ImmutableArray<Field> Path) left, (LocalVariable Root, ImmutableArray<Field> Path) right)
    {
        return ReferenceEquals(left.Root, right.Root) && left.Path.SequenceEqual(right.Path);
    }
}