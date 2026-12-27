using System.Collections.Immutable;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.ProgramAnalysis.Handling;

/// <summary>
/// One thing a body does with a value that a readonly variable would refuse. <see cref="By"/> says what does it: the member
/// that changes the value, the place that keeps it, or the callee it is passed to, whose own handling is <see cref="Inside"/>.
/// </summary>
internal sealed record HandlingUse(HandlingKind Kind, ImmutableHashSet<Held> Held, SyntaxNode At, SyntaxNode Site, Expression Value, string By)
{
    public HandlingKind? Inside { get; init; }

    public CalledMember? Called { get; init; }

    public bool IsInOwnInstance { get; init; }
}

internal sealed partial class HandlingCheck(FlowGraphs flowGraphs, object member, IReadOnlyList<object> roots, HeldValues values, PurityInference purity, Changeability changeability, Func<CalledMember, HandlingSignature?> signatureOf,
    Func<IMistType, IEnumerable<TypeParameter?>> formattedBy)
{
    private readonly ForeignReads foreign = new(changeability);
    private ImmutableHashSet<InstancePart>? unfollowed;

    public IEnumerable<HandlingUse> Of(object root)
    {
        return BodyWalker.DescendantsAndSelf(root).SelectMany(At)
            .Concat(CalledMember.Chaining(root, member) is { } chained ? Passes(chained) : []);
    }

    private IEnumerable<HandlingUse> At(object node)
    {
        return Changes(node).Concat(Stores(node)).Concat(References(node)).Concat(ImpliedChanges(node)).Concat(PassesContext(node)).Concat(DropsContext(node)).Concat(DropsInContext(node))
            .Concat(values.CallsAt(node).SelectMany(called => Passes(called, node as Expression)).Select(use => node is Expression call ? use with { Site = call.Node } : use));
    }

    private IEnumerable<HandlingUse> ImpliedChanges(object node)
    {
        return values.ImpliedCalls(node).Where(called => HeldValues.IsOnOwnInstance(called) && !called.IsForeign).SelectMany(called => ChangesInstance(called, node as Expression))
            .Select(use => use with { At = SiteOf(node, use.Value), Site = SiteOf(node, use.Value) });
    }

    /// <summary>
    /// What a method called on this instance changes in one part of it. A part this body used where it is not followed, or let
    /// unseen code reach, may have been put in any field, so each of those counts too.
    /// </summary>
    private ImmutableHashSet<Held> ReachedIn(InstancePart part)
    {
        var linked = values.LinkedTo([part]);

        if(values.Stored.IsSubsetOf(linked))
        {
            return linked;
        }

        if(unfollowed is null)
        {
            unfollowed = [];
            unfollowed = [.. roots.SelectMany(BodyWalker.DescendantsAndSelf).SelectMany(UsesElsewhere)
                .Where(use => !use.IsInOwnInstance).SelectMany(use => use.Held).Select(held => held.Source).OfType<InstancePart>()];
        }

        var isAnything = Unseen.Any(held => ReferenceEquals(held.Source, Held.Anything));
        var reached = values.LinkedTo(unfollowed.Union(Unseen.Select(held => held.Source).OfType<InstancePart>()).Add(isAnything ? Held.This : part));

        return reached.Union(values.Stored.Where(held => isAnything || Unseen.Any(handed => ReferenceEquals(handed.Source, held.Source))));
    }

    private IEnumerable<HandlingUse> UsesElsewhere(object node)
    {
        return Changes(node).Concat(Stores(node)).Concat(References(node)).Concat(values.CallsAt(node)
            .SelectMany(called => HeldValues.IsOnOwnInstance(called) ? PassesArguments(called) : Passes(called, node as Expression)));
    }

    private ImmutableHashSet<Held> HeldBy(Expression value)
    {
        return changeability.IsGoverned(value.Type) ? Held.Nothing : values.Of(value);
    }

    private IEnumerable<HandlingUse> Changes(object node)
    {
        if(node is InvocationExpression { Method: { } method } && TaskResult.IsDrop(method))
        {
            yield break;
        }

        Expression? changed = null;

        string? describe(Expression receiver)
        {
            changed = receiver;
            return receiver is ThisExpression || values.IsOwnCopy(receiver) || IsNamedReadonly(receiver) || HeldBy(receiver).IsEmpty ? null : "";
        }

        var call = ReadonlyLocalReceivers.MutableImplicitCall(flowGraphs,
            node, values.ScrutineeOf(node), purity.IsReadonly, purity.IsReadonlyGetter, purity.IsReadonlyGetter, describe: describe);

        if(call is null && node is InvocationExpression { Method: not null } or IndexExpression { Slice.Method: not null })
        {
            call = ReadonlyLocalReceivers.MutableCall(flowGraphs, (Expression)node, purity.IsReadonly, describe: describe);
        }

        if(call is null && node is Expression read)
        {
            call = ReadonlyLocalReceivers.MutableGetter(flowGraphs, read, values.DirectionOf(node) & AccessDirection.Read, purity.IsReadonlyGetter, purity.IsReadonlyGetter, describe: describe);
        }

        if(call is { Member: var mutating } && changed is not null)
        {
            yield return new HandlingUse(HandlingKind.Changed, HeldBy(changed), SiteOf(node, changed), SiteOf(node, changed), changed, $"call '{mutating}'");
        }

        foreach(var formatted in FormattingCallbacks.Sites(node))
        {
            var held = HeldBy(formatted);

            if(purity.Formatting.DirectFormatters(flowGraphs.Clones, formatted.Type).Any(formatter => !purity.IsReadonly(formatter)))
            {
                yield return new HandlingUse(HandlingKind.Changed, held, formatted.Node, formatted.Node, formatted, "call 'ToString'");
            }
            else if(PurityJudge.DefinitionOf(formatted.Type) is TypeParameter)
            {
                yield return new HandlingUse(HandlingKind.Formatted, held, formatted.Node, formatted.Node, formatted, "call 'ToString'");
            }
        }
    }

    private IEnumerable<HandlingUse> Stores(object node)
    {
        foreach(var (target, value) in StoresAt(node))
        {
            if(Written(target) is { } written)
            {
                yield return written;
            }

            if(target is LocalReferenceExpression { Local.IsRef: false } || (values.IsFollowed(values.StoragesOf(target)) && !(target is LocalReferenceExpression { Local.IsRef: true })))
            {
                continue;
            }

            if(values.SetterAt(target, value) is { Member: PropertyAccessor { IsAuto: false } } setter)
            {
                foreach(var passed in Passes(setter))
                {
                    yield return passed;
                }
            }
            else if(!values.IsFollowed(values.StoragesOf(target)))
            {
                yield return new HandlingUse(HandlingKind.Kept, HeldBy(value), value.Node, target.Node, value, PlaceOf(target)) { IsInOwnInstance = values.StoragesOf(target).Count > 0 };
            }
        }
    }

    private static IEnumerable<(Expression Target, Expression Value)> StoresAt(object node)
    {
        return node switch
        {
            AssignmentExpression assignment => Deconstructions.Stores(assignment),
            SwapExpression or ReplaceExpression => Exchanges.Stores(node),
            CompoundAssignmentExpression compound => [(compound.Target, compound)],
            _ => [],
        };
    }

    private HandlingUse? Written(Expression target)
    {
        var location = Operands.Unwrapped(target);

        if(ReadonlyReceiverPath.ReceiverOf(location) is not { } receiver || values.StoragesOf(location).Count > 0 || IsNamedReadonly(receiver))
        {
            return null;
        }

        var setter = location switch
        {
            _ when StorageLocations.ReturnedReference(location) is not null => null,
            MemberAccessExpression { Member: PropertyResult { Property: var property } } => ReadonlyInference.Declared(property.Setter, property.Modifiers),
            ExtensionPropertyAccessExpression { Property: var property } => ReadonlyInference.Declared(property.Setter, property.Modifiers),
            IndexExpression { Indexer: { } indexer } => ReadonlyInference.Declared(indexer.Setter, indexer.Modifiers),
            _ => default(MemberModifiers?),
        };

        return setter is { IsReadonly: true } || (setter is not null && values.IsOwnCopy(receiver))
            ? null
            : new HandlingUse(HandlingKind.Changed, HeldBy(receiver), target.Node, target.Node, receiver, $"write to {PlaceOf(location)}");
    }

    private IEnumerable<HandlingUse> References(object node)
    {
        var referenced = node switch
        {
            LocalDeclarationStatement { Local: { IsRef: true, IsReadonly: false }, Initializer: { } referent } => referent,
            RefRebindStatement { Local.IsReadonly: false } rebind => rebind.Source,
            ReturnStatement { IsRef: true, Value: { } value, TargetType: not null } => value,
            _ => null,
        };

        return referenced is not null && Written(referenced) is { } written ? [written] : [];
    }

    private IEnumerable<HandlingUse> Passes(CalledMember called, Expression? at = null)
    {
        return PassesArguments(called).Concat(ChangesInstance(called, at));
    }

    private IEnumerable<HandlingUse> PassesArguments(CalledMember called)
    {
        foreach(var argument in called.Arguments)
        {
            if(argument.IsByWritableReference && Written(argument.Value) is { } written)
            {
                yield return written;
            }

            var held = called.IsForeign ? foreign.Left(HeldBy(argument.Value), argument) : HeldBy(argument.Value);

            if(held.IsEmpty || (called.IsForeign && called.Member is Method reading && purity.IsReadonly(reading)))
            {
                continue;
            }

            if(signatureOf(called) is not { } signature)
            {
                if(!called.IsPure && (called.IsForeign || argument.Parameter is not Parameter { Modifier.IsReadonly: true }))
                {
                    yield return Passed(called, argument, held, null);
                }

                continue;
            }

            var home = values.HomeOf(called);
            var followed = values.IsFollowed(home);

            foreach(var misuse in signature.MisusesOf(argument.Parameter!, followed).OrderBy(misuse => misuse.Kind))
            {
                var closed = Closed(misuse, called, held);

                if(!closed.IsEmpty)
                {
                    yield return Passed(called, argument, closed, misuse.Kind) with { IsInOwnInstance = home.Count > 0 && !signature.Misuses.Contains(misuse) };
                }
            }
        }
    }

    private IEnumerable<HandlingUse> ChangesInstance(CalledMember called, Expression? at)
    {
        if(called.Member is not Constructor && (called.RunsOnInstance || called.Building is not null) && (called.Receiver ?? at ?? called.Arguments.Select(argument => argument.Value).FirstOrDefault()) is { } receiver)
        {
            var own = OwnCopyOf(called);

            if(own.IsEmpty)
            {
                foreach(var leaked in Leaks(called, receiver))
                {
                    yield return leaked;
                }

                yield break;
            }

            if(signatureOf(called) is not { } signature)
            {
                if(called.Member is Method method ? !purity.IsReadonly(method) : called.Member is PropertyAccessor { IsAuto: false })
                {
                    yield return new HandlingUse(HandlingKind.Changed, own, receiver.Node, receiver.Node, receiver, $"call '{called.Name}'");
                }

                yield break;
            }

            ImmutableHashSet<Held> changed = [.. signature.Misuses.SelectMany(misuse => misuse.Source is InstancePart part
                ? Closed(misuse, called, HeldValues.IsOnOwnInstance(called) ? ReachedIn(part).Union(values.InstanceAt(at, part)) : own) : [])];

            yield return new HandlingUse(HandlingKind.Changed, changed, receiver.Node, receiver.Node, receiver, $"call '{called.Name}'");
        }
    }

    private IEnumerable<HandlingUse> Leaks(CalledMember called, Expression receiver)
    {
        var held = HeldBy(receiver);

        return held.IsEmpty || signatureOf(called) is not { } signature ? []
            : signature.Misuses.Where(misuse => misuse is { Source: InstancePart } && misuse.Kind is HandlingKind.Kept or HandlingKind.PassedOn)
                .Select(misuse => new HandlingUse(HandlingKind.Changed, Closed(misuse, called, held), receiver.Node, receiver.Node, receiver, $"call '{called.Name}'"));
    }

    private ImmutableHashSet<Held> OwnCopyOf(CalledMember called)
    {
        return called.Receiver switch
        {
            null when called.Building is { } creation => HeldBy(creation),
            null or ThisExpression => values.Instance,
            var receiver => values.IsOwnCopy(receiver) && !IsNamedReadonly(receiver) ? HeldBy(receiver) : Held.Nothing,
        };
    }

    private ImmutableHashSet<Held> Closed(Misuse misuse, CalledMember called, ImmutableHashSet<Held> held)
    {
        var closed = misuse is { Kind: HandlingKind.Formatted, OnlyIf: { } formatted }
            ? formattedBy(called.Closing.Apply(formatted, interner: null))
            : changeability.Closed(misuse.OnlyIf, called.Closing);

        return [.. closed.SelectMany(parameter => held.Select(value => value with { OnlyIf = value.OnlyIf ?? parameter }))];
    }

    private static HandlingUse Passed(CalledMember called, HandedArgument argument, ImmutableHashSet<Held> held, HandlingKind? inside)
    {
        return new HandlingUse(inside is HandlingKind.Formatted ? HandlingKind.Formatted : HandlingKind.PassedOn, held, argument.Value.Node, argument.Value.Node, argument.Value, called.Name)
        {
            Inside = inside,
            Called = called,
        };
    }

    private static bool IsNamedReadonly(Expression receiver)
    {
        return ReadonlyReceiverPath.PathOf(receiver, static local => ReadonlyLocalReceivers.IsReadonlyLocal(local) || local is { IsFailed: false, Parameter.Modifier.IsReadonly: true }) is not null;
    }

    private static SyntaxNode SiteOf(object node, Expression receiver)
    {
        return node switch
        {
            Expression expression => expression.Node,
            Pattern pattern => pattern.Node,
            PropertySubpattern subpattern => subpattern.Node,
            _ => receiver.Node,
        };
    }

    private static string PlaceOf(Expression target)
    {
        return Operands.Unwrapped(target) switch
        {
            FieldReferenceExpression field => $"'{field.Field.Name}'",
            BackingFieldReferenceExpression => "'field'",
            PropertyReferenceExpression property => $"'{property.Property.Name}'",
            MemberAccessExpression access => $"'{access.MemberName}'",
            ExtensionPropertyAccessExpression extension => $"'{extension.Property.Name}'",
            LocalReferenceExpression reference => $"'{reference.Local.Name}'",
            IndexExpression => "an element",
            _ => "a reference",
        };
    }
}