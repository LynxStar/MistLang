using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

/// <summary>
/// Where a call changes its struct receiver in place (ownership-v3 Requirement 7.2): a member of an owned struct whose
/// this-tier is borrowed, and an extension member over an owned struct value held at borrowed, which takes the caller's
/// location as its receiver. Such a receiver is a storage location the caller may write, never a copy of one.
/// </summary>
internal static class StructReceivers
{
    [ThreadStatic]
    private static HashSet<Method>? judging;

    public static bool ByLocation(Method method, ThisTiers? tiers = null)
    {
        var declaration = method.ClosedBlock is not null ? method.SourceDeclaration ?? method : method;
        if(method.Modifiers.IsStatic || ThisTiers.ValueReceiver(declaration) is null)
        {
            return false;
        }

        if(tiers is not null)
        {
            return tiers.Required(declaration) == ThisTier.Borrowed;
        }

        judging ??= new HashSet<Method>(ReferenceEqualityComparer.Instance);
        if(!judging.Add(declaration))
        {
            return false;
        }

        try
        {
            return new ThisTiers().Required(declaration) == ThisTier.Borrowed;
        }
        finally
        {
            _ = judging.Remove(declaration);
        }
    }

    public static bool Changes(Method method, ThisTiers tiers)
    {
        if(method.Modifiers.IsStatic || method is Constructor)
        {
            return false;
        }

        if(method.DeclaringBlock is not null || method.ClosedBlock is not null)
        {
            return ByLocation(method, tiers);
        }

        return method.DeclaringType is StructType owner && OwnedTypes.IsOwnedType(owner, OwnedSlots.Clones) && tiers.Required(method) == ThisTier.Borrowed;
    }

    public static Expression? Changed(InvocationExpression invocation, ThisTiers tiers)
    {
        return invocation.Method is { } callee && invocation.Receiver is MemberAccessExpression { IsConditional: false, Receiver: var receiver }
            && ThisTiers.IsValue(Requirement.Unrefined(receiver.Type)) && Changes(callee, tiers)
                ? receiver
                : null;
    }

    public static Expression? ChangedCopy(InvocationExpression invocation, ThisTiers tiers)
    {
        var receiver = invocation.Receiver switch
        {
            MemberAccessExpression { IsConditional: true } access => access.Receiver,
            MethodGroupExpression { IsConditional: true } group => group.Receiver,
            _ => null,
        };

        return invocation.Method is { } callee && Changes(callee, tiers) ? receiver : null;
    }

    public static bool IsLocated(LocalVariable local, object? member)
    {
        return ReferenceEquals(local, ThisTiers.ValueReceiver(member)) && member is Method method && ByLocation(method);
    }

    public static bool IsDeclaredReadonly(object? member)
    {
        return member switch
        {
            Method { Modifiers.IsReadonly: true } => true,
            Method { DeclaringType: StructType { IsReadonly: true } } => true,
            Property { DeclaringType: StructType { IsReadonly: true } } or Indexer { DeclaringType: StructType { IsReadonly: true } } => true,
            Property { Modifiers.IsReadonly: true } or Indexer { Modifiers.IsReadonly: true } => true,
            _ => false,
        };
    }
}