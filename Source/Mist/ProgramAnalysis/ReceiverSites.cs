using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.ProgramAnalysis;

/// <summary>
/// The call-site rules of a struct receiver a call changes in place (ownership-v3 Requirement 7.2,
/// <see cref="StructReceivers"/>): the receiver is writable storage, and a location the backend can lend. A pattern variable
/// of a <c>linear</c> or <c>affine</c> struct is a copy of the value it tests, so a change made through it would reach the
/// copy and leave the tested value as it was.
/// </summary>
internal static class ReceiverSites
{
    public static bool Replaces(Expression target, object? member)
    {
        return OwnershipAnalyzer.Unwrapped(target) is ThisExpression self && ThisTiers.IsValue(Requirement.Unrefined(self.Type))
            && OwnedSlots.IsOwnedValue(self.Type) && member is not Constructor;
    }

    public static ReadonlyHit? Readonly(Expression receiver, object? member)
    {
        return ReadonlyStorage.Of(receiver, member, leaseRoots: true) is { } hit
            && (hit.Descriptor == ProgramAnalysisDiagnostics.ReadonlyFieldAssigned || hit.Descriptor == ProgramAnalysisDiagnostics.ReadonlyVariableReassigned)
            && !(hit.At is LocalReferenceExpression { Local: var root } && ReferenceEquals(root, ThisTiers.ExtensionReceiver(member)))
                ? hit
                : null;
    }

    public static string? Unsupported(Expression receiver, Method callee, IReadOnlyDictionary<LocalVariable, Expression> narrowed)
    {
        if(FreshLeaves.All(receiver))
        {
            return null;
        }

        if(StructReceivers.ByLocation(callee) && StorageLocations.NotALocation(OwnershipAnalyzer.Unwrapped(receiver)) is { } what)
        {
            return $"{what} is not a storage location";
        }

        return Copied(receiver, narrowed);
    }

    public static string? Copied(Expression location, IReadOnlyDictionary<LocalVariable, Expression> narrowed)
    {
        var current = OwnershipAnalyzer.Unwrapped(location);
        while(current is MemberAccessExpression { Member: FieldResult, Receiver: var holder } && ThisTiers.IsValue(Requirement.Unrefined(holder.Type)))
        {
            current = OwnershipAnalyzer.Unwrapped(holder);
        }

        return current is LocalReferenceExpression { Local: { Ownership: not OwnershipKind.Owned } bound } && LendingConvention.Located(bound.Type) && narrowed.TryGetValue(bound, out var scrutinee)
            && !FreshLeaves.All(scrutinee)
                ? $"the pattern variable '{bound.Name}' holds a copy of the value it tests"
                : null;
    }
}