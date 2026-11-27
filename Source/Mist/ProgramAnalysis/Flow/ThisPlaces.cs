using System.Runtime.CompilerServices;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;

namespace Mist.ProgramAnalysis.Flow;

/// <summary>
/// The root that <c>this</c> is in a body, so the flow can hold its state as it holds a local's: one synthetic local per
/// instance body of an owned value type, which the body's closures share, or in a member of an extension block over an owned
/// value type the block's receiver, at the member's own tier (<see cref="ThisTiers.Receiver"/>). A body whose <c>this</c> is
/// not an owned value has none.
/// </summary>
internal static class ThisPlaces
{
    private static readonly ConditionalWeakTable<object, LocalVariable> Selves = new();

    private static readonly ConditionalWeakTable<LocalVariable, Origin> Origins = new();

    public static LocalVariable? Root(object body)
    {
        return Root(FlowGraphs.Shared.MemberOf(body), body, new ThisTiers());
    }

    public static LocalVariable? Root(object? member, object body, ThisTiers tiers)
    {
        if(tiers.Receiver(member, body) is { } receiver)
        {
            return receiver;
        }

        if(member is null || Declaring(member) is not { } type || !OwnedSlots.IsOwnedValue(type))
        {
            return null;
        }

        return Selves.GetValue(body, key =>
        {
            var self = new LocalVariable("this", type);
            Origins.AddOrUpdate(self, new Origin(member, key));
            return self;
        });
    }

    public static (object Member, object Body)? OriginOf(LocalVariable local)
    {
        return Origins.TryGetValue(local, out var origin) ? (origin.Member, origin.Body) : null;
    }

    private static IMistType? Declaring(object member)
    {
        return member switch
        {
            Method { Modifiers.IsStatic: false, DeclaringBlock: null, DeclaringType: { } type } => type,
            Property { Modifiers.IsStatic: false, DeclaringBlock: null, DeclaringType: { } type } => type,
            Indexer { Modifiers.IsStatic: false, DeclaringType: { } type } => type,
            Field { Modifiers.IsStatic: false, DeclaringType: { } type } => type,
            _ => null,
        };
    }

    private sealed record Origin(object Member, object Body);
}