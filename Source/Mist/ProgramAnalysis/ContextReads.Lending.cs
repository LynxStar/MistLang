using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.ProgramAnalysis;

internal sealed partial class ContextReads
{
    private void Lend(ContextCalls calls, HashSet<LocalVariable> bindings)
    {
        foreach(var site in calls.Sites)
        {
            var within = site.Within ?? site.Home;
            var owned = Closed(ReadsOf(site.Callee), site.Callee, site.Keys).Where(read => OwnedTypes.IsOwnedValue(read.Key, clones)).ToList();
            if(owned.Count == 0)
            {
                continue;
            }

            if(site.About is FunctionReferenceExpression or LambdaExpression || site.Closure is not null)
            {
                _ = owned.RemoveAll(read => calls.Unmet(site, read.Key) is not null);
            }

            if(owned.Count == 0)
            {
                continue;
            }

            if(site.About is FunctionReferenceExpression reference)
            {
                Capture(reference, reference.Method is { DeclaringType: null, DeclaringBlock: null } ? "local function" : "method group", site, owned[0], within, bindings);
            }
            else if(site.Closure is { } closure)
            {
                if(owned.FirstOrDefault(read => InstallationOf(site, read.Key) is not { Closure: not null }) is { } escaping)
                {
                    Capture(closure, "lambda", site, escaping, within, bindings);
                }
            }
            else if(site.Anchor is { } anchor && site.Node is { } node)
            {
                foreach(var read in owned)
                {
                    var entry = InstallationOf(site, read.Key);
                    if(entry is null && calls.Unmet(site, read.Key) is not null)
                    {
                        continue;
                    }

                    var lender = Lender(entry, within, read, node);
                    Add(anchor, lender, read);
                    if(read.Tier == ThisTier.Borrowed && ThisRooted(lender))
                    {
                        _ = installedThrough.TryAdd(ContextCalls.DeclarationOf(within), read);
                    }
                }
            }
        }
    }

    private static ContextHeld? InstallationOf(ContextSite site, IMistType key)
    {
        for(var entry = site.Held; entry is not null; entry = entry.Outer)
        {
            if(ContextKeys.Same(entry.Key, key) && ReferenceEquals(entry.Owner, site.Within) && (entry.Scope is not null || site.Closure is null)
                && (site.Closure is null || entry.Closure is null || ReferenceEquals(entry.Closure, site.Closure)))
            {
                return entry;
            }
        }

        return null;
    }

    private void Capture(Expression at, string closure, ContextSite site, ContextRead read, object within, HashSet<LocalVariable> bindings)
    {
        if(captures.ContainsKey(at))
        {
            return;
        }

        var entry = InstallationOf(site with { Closure = null }, read.Key);
        var lender = Lender(entry, within, read, at.Node);
        var installed = entry?.Scope is { } scope && (scope.Binding is not null || !Relays(scope, bindings));
        captures[at] = new ContextCapture(at, closure, Display(lender), installed ? ThisTier.Owned : read.Tier, read);
    }

    private static string Display(Expression lender)
    {
        return OwnershipAnalyzer.Unwrapped(lender) switch
        {
            LocalReferenceExpression { Local: var local } => local.Name,
            ThisExpression => "this",
            MemberAccessExpression access => $"{Display(access.Receiver)}.{access.MemberName}",
            FieldReferenceExpression field => field.Field.Name,
            _ => "the installed value",
        };
    }

    private Expression Lender(ContextHeld? entry, object within, ContextRead read, SyntaxNode node)
    {
        if(entry?.Scope is { } scope)
        {
            return scope.Binding is { } binding ? new LocalReferenceExpression(node, binding)
                : OwnershipAnalyzer.Unwrapped(scope.Value) switch
                {
                    LocalReferenceExpression { Local: var local } => new LocalReferenceExpression(node, local),
                    ThisExpression or MemberAccessExpression or FieldReferenceExpression => scope.Value,
                    _ => new LocalReferenceExpression(node, PendingLoans.Installation(scope)),
                };
        }

        return new LocalReferenceExpression(node, HeldLease(within, read.Key));
    }

    private LocalVariable HeldLease(object within, IMistType key)
    {
        var found = heldBy.FirstOrDefault(pair => ReferenceEquals(pair.Key.Member, within) && ContextKeys.Same(pair.Key.Key, key)).Value;
        if(found is not null)
        {
            return found;
        }

        var tier = ReadsOf(within).FirstOrDefault(read => ContextKeys.Same(read.Key, key))?.Tier ?? ThisTier.Frozen;
        var clause = within is Method method ? (method.SourceDeclaration ?? method).ContextBindingsList.FirstOrDefault(binding => ContextKeys.Same(binding.ContextType, key)) : null;
        var lease = (clause is not null ? ClauseLocal((Method)within, clause) : null)
            ?? new LocalVariable($"the {TypeDisplay.Mist(key)} {Named(within)} holds from its caller", key)
            {
                Ownership = tier == ThisTier.Borrowed ? OwnershipKind.Borrowed : OwnershipKind.Frozen,
            };
        heldBy[(within, key)] = lease;
        _ = held.Add(lease);
        return lease;
    }

    private static string Named(object within)
    {
        return within is Method method ? NameOf(method) : "an accessor";
    }

    private void Add(object call, Expression lender, ContextRead read)
    {
        var modifier = read.Tier == ThisTier.Borrowed ? new ParameterModifier(false, false, OwnershipKind.Borrowed)
            : ViewsOnly(lender) ? new ParameterModifier(IsReadonly: true, IsRef: true, OwnershipKind.Unrestricted)
            : new ParameterModifier(false, false, OwnershipKind.Frozen);
        var parameter = new Parameter($"the {TypeDisplay.Mist(read.Key)} {read.Through} reads from context", read.Key, modifier);

        if(!arguments.TryGetValue(call, out var lent))
        {
            arguments[call] = lent = [];
        }

        implicitArguments[lender] = read;
        if(call is WithBlockStatement scope)
        {
            released[scope.Body] = scope;
        }

        var index = lent.FindIndex(known => ContextKeys.Same(known.Parameter.Type, read.Key));
        if(index < 0)
        {
            lent.Add(new CallArgument(lender, parameter, modifier));
        }
        else if(read.Tier == ThisTier.Borrowed)
        {
            lent[index] = new CallArgument(lender, parameter, modifier);
        }
    }

    private static bool ThisRooted(Expression lender)
    {
        var current = OwnershipAnalyzer.Unwrapped(lender);
        while(current is MemberAccessExpression { Receiver: var receiver })
        {
            current = OwnershipAnalyzer.Unwrapped(receiver);
        }

        return current is ThisExpression;
    }

    private static bool ViewsOnly(Expression lender)
    {
        return OwnershipAnalyzer.Unwrapped(lender) is LocalReferenceExpression { Local: var local }
            && (local is { IsRef: true, IsReadonly: true } || local.Parameter is { Modifier: { IsRef: true, IsReadonly: true } });
    }

    /// <summary>
    /// Whether a clause binding's own uses change the value or need <c>borrowed</c>: a write or exchange through it, a call on it
    /// whose member needs <c>this</c> borrowed or more, a <c>ref</c> local of it, a pass at <c>borrowed</c>, <c>ref</c> or
    /// <c>owned</c>, which the installed value refuses but which is never less than a borrow, an installation of it or of a path
    /// in it whose reads need <c>borrowed</c>, or any of these through a local or pattern variable that aliases it.
    /// </summary>
    private static bool Changes(Block? body, LocalVariable local, ThisTiers tiers)
    {
        return body is not null && (LocalDemands.Of(body, tiers).Reached(local) >= ThisTier.Borrowed || BodyWalker.DescendantsAndSelf(body).Any(node => node switch
        {
            AssignmentExpression assignment => Deconstructions.Pairs(assignment).Any(pair => Through(pair.Target, local)),
            CompoundAssignmentExpression compound => Through(compound.Target, local),
            SwapExpression or ReplaceExpression => Exchanges.Written(node).Any(written => Rooted(written, local)),
            LocalDeclarationStatement { Local: { IsRef: true, IsReadonly: false }, Initializer: { } initializer } => Rooted(initializer, local),
            InvocationExpression { Method: { } method } call when ThisTiers.ReceiverOf(call) is { } receiver && Rooted(receiver, local)
                && (ThisTiers.DropsReceiver(method) || tiers.Required(method, receiver.Type) >= ThisTier.Borrowed) => true,
            _ => CallArguments.WithContext(node, OwnedSlots.Clones).Any(pair => Rooted(pair.Argument, local)
                && pair.Taken is { Ownership: OwnershipKind.Borrowed or OwnershipKind.Owned } or { IsRef: true, IsReadonly: false }),
        }));
    }

    private static bool Through(Expression target, LocalVariable local)
    {
        return OwnershipAnalyzer.Unwrapped(target) is not LocalReferenceExpression && Rooted(target, local);
    }

    private static bool Rooted(Expression expression, LocalVariable local)
    {
        var current = OwnershipAnalyzer.Unwrapped(expression);
        while(current switch { MemberAccessExpression access => access.Receiver, IndexExpression index => index.Receiver, _ => null } is { } receiver)
        {
            current = OwnershipAnalyzer.Unwrapped(receiver);
        }

        return current is LocalReferenceExpression reference && ReferenceEquals(reference.Local, local);
    }
}