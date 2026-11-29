using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

/// <summary>
/// The call-site rules of a struct receiver a call changes in place (ownership-v3 Requirement 7.2,
/// <see cref="StructReceivers"/>): the receiver is writable storage, and a location the backend can lend. A pattern variable
/// of an owned struct is a copy of the value it tests, so a change made through it would reach the copy and leave the tested
/// value as it was, and an owned field exchanged out of it would still be held by the tested value.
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
            && !(hit.At is LocalReferenceExpression { Local: var root } && ReferenceEquals(root, ThisTiers.ExtensionReceiver(member)))
                ? hit
                : null;
    }

    public static string? Unsupported(Expression receiver, Method callee, IReadOnlyDictionary<LocalVariable, Expression> narrowed, ThisTiers tiers)
    {
        if(FreshLeaves.All(receiver))
        {
            return null;
        }

        if(StructReceivers.ByLocation(callee) && StorageLocations.NotALocation(OwnershipAnalyzer.Unwrapped(receiver)) is { } what)
        {
            return $"{what} is not a storage location";
        }

        if(CopiedPlace(receiver) is { } copy && Duplicates(receiver.Type, callee, tiers))
        {
            return $"{copy} is not a storage location";
        }

        return Copied(receiver, narrowed);
    }

    private static string? CopiedPlace(Expression receiver)
    {
        var fields = 0;
        var current = receiver;
        while(true)
        {
            if(current is MemberAccessExpression { Member: FieldResult { Field.Modifiers.IsStatic: false }, Receiver: var holder } && ThisTiers.IsValueHolder(holder.Type))
            {
                fields++;
                current = holder;
            }
            else if(Transparent(current) is { } bare)
            {
                current = bare;
            }
            else
            {
                break;
            }
        }

        var copies = (current is CastExpression { Operator: null } || OwnershipAnalyzer.Unwrapped(current) is SwitchExpression or CoalesceExpression)
            && ThisTiers.IsValueHolder(current.Type)
            && OwnershipAnalyzer.Selected(current).Any(leaf => StorageLocations.NotALocation(Denoted(leaf)) is null);
        return copies ? string.Concat(Enumerable.Repeat("a field of ", fields)) + "a computed value" : null;
    }

    private static Expression? Transparent(Expression wrapper)
    {
        return wrapper switch
        {
            ResultIdentityExpression identity => identity.Operand,
            AsExpression converted => converted.Operand,
            ImplicitConversionExpression { Operator: null } conversion => conversion.Operand,
            _ => null,
        };
    }

    private static Expression Denoted(Expression leaf)
    {
        return leaf is ResultIdentityExpression { Operand: var operand } ? Denoted(OwnershipAnalyzer.Unwrapped(operand)) : leaf;
    }

    /// <summary>
    /// A consuming <c>Drop</c> ends the value the copy was read from as well, so it leaves no second holder:
    /// <c>((TS)t).Drop()</c> on a linear struct runs its Drop once.
    /// </summary>
    private static bool Duplicates(IMistType type, Method callee, ThisTiers tiers)
    {
        return !ThisTiers.DropsReceiver(callee) && (LendingConvention.Located(type) || (OwnedSlots.IsOwnedValue(type)
            && tiers.FieldUses(callee.SourceDeclaration ?? callee).Any(use => use.Value.HasFlag(FieldUse.Writes) && OwnedSlots.IsOwned(use.Key, use.Key.DeclaringType) && OwnedSlots.IsOwnedValue(use.Key.Type))));
    }

    public static IReadOnlyDictionary<LocalVariable, Expression> PatternCopies(IEnumerable<object> nodes)
    {
        var copies = new Dictionary<LocalVariable, Expression>(ReferenceEqualityComparer.Instance);
        foreach(var site in PatternBindings.Sites(nodes).Where(site => !site.Payload))
        {
            _ = copies.TryAdd(site.Binding, site.Scrutinee);
        }

        return copies;
    }

    public static (string Subject, string Reason, bool Asynchronous)? Closure(object node, object? member)
    {
        var inStruct = member switch
        {
            Method { Modifiers.IsStatic: false, DeclaringType: StructType } or Property { Modifiers.IsStatic: false, DeclaringType: StructType } => true,
            Indexer { DeclaringType: StructType } or Constructor { DeclaringType: StructType } => true,
            _ => false,
        };

        return node switch
        {
            LambdaExpression lambda when inStruct && ThisReach.Reaches(lambda)
                => ("this", "a lambda cannot reach a struct's 'this', which is its receiver's location", false),
            LocalFunctionStatement { Function.Modifiers.IsAsync: true } local when inStruct && ThisReach.Reaches(local.Body)
                => ("this", "an async local function cannot take a struct's 'this', which is its receiver's location", true),
            FunctionReferenceExpression { Receiver: null, Method: { DeclaringType: null, DeclaringBlock: null, Modifiers.IsStatic: false, Body: { } body } }
                when inStruct && ThisReach.Reaches(body)
                => ("this", "a local function used as a value cannot take a struct's 'this', which is its receiver's location", false),
            LambdaExpression or LocalFunctionStatement when ThisTiers.ValueReceiver(member) is { } receiver && OwnedTypes.IsCopyable(receiver.Type, OwnedSlots.Clones)
                && StructReceivers.IsLocated(receiver, member)
                && BodyWalker.DescendantsAndSelf(node).OfType<LocalReferenceExpression>().Any(reference => ReferenceEquals(reference.Local, receiver))
                => (receiver.Name, "a lambda or a local function cannot capture a receiver that is the caller's location", false),
            _ => null,
        };
    }

    public static string? Copied(Expression location, IReadOnlyDictionary<LocalVariable, Expression> narrowed)
    {
        var current = OwnershipAnalyzer.Unwrapped(location);
        while(current is MemberAccessExpression { Member: FieldResult, Receiver: var holder } && ThisTiers.IsValue(Requirement.Unrefined(holder.Type)))
        {
            current = OwnershipAnalyzer.Unwrapped(holder);
        }

        return current is LocalReferenceExpression { Local: { Ownership: not OwnershipKind.Owned } bound } && Copies(bound.Type) && narrowed.TryGetValue(bound, out var scrutinee)
            && !FreshLeaves.All(scrutinee)
                ? $"the pattern variable '{bound.Name}' holds a copy of the value it tests"
                : null;
    }

    private static bool Copies(IMistType type)
    {
        return LendingConvention.Located(type) || (ThisTiers.IsValue(Requirement.Unrefined(type)) && OwnedSlots.IsOwnedValue(type));
    }
}