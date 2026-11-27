using Mist.ProgramAnalysis.Rules;

namespace Mist.ProgramAnalysis;

/// <summary>
/// Enforces <see cref="Common.Diagnostics.ProgramAnalysisDiagnostics.NotAnOwningSlot"/> (ownership-v3 Requirement 7.4 and 7.5): only an
/// Owning_Slot can be lent as <c>borrowed ref</c>. An owned local or parameter, a <c>borrowed ref</c> parameter and an untiered
/// copyable local own their location; a <c>borrowed</c> binding owns only its fields, since its own location holds a lease;
/// every step must be a field <see cref="OwnedSlots"/> counts as owned.
/// </summary>
internal static class OwningSlots
{
    public static string? Why(SlotRoot root)
    {
        if(root.Silent)
        {
            return null;
        }

        switch(root.Start)
        {
            case SlotStart.RefCall:
                return root.Aliases.Count == 0 ? "the reference it returns names no owning slot" : root.Aliases.Select(Why).FirstOrDefault(reason => reason is not null);
            case SlotStart.Computed:
                return "it is not a storage location";
            case SlotStart.This when root.IsRoot:
                return "'this' itself is not a slot; lend one of its fields";
            case SlotStart.StaticField:
                return "a static field owns nothing";
            case SlotStart.Element:
                return "an element of an array owns nothing";
        }

        if(!root.Steps.All(step => OwnedSlots.IsOwned(step.Field, step.Holder)))
        {
            return "a field of an ordinary type owns nothing";
        }

        return root.Tier switch
        {
            RootTier.Owned or RootTier.SlotLease => null,
            _ when root.Copyable => null,
            RootTier.Borrowed => root.IsRoot ? "the location of a 'borrowed' binding holds a lease, so only its fields can be lent" : null,
            RootTier.Frozen => "it is reached through a frozen lease, which holds no ownership",
            RootTier.ReadonlyRef or RootTier.Copied => "it is reached through a readonly ref lease, which holds no ownership",
            _ => "it is reached through a binding that holds no ownership",
        };
    }
}