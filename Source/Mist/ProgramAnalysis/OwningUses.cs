using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis;

internal enum UseKind
{
    Store,
    Argument,
    Receiver,
    Return,
    Element,
    Split,
    Install,
    Pattern,
}

internal sealed record OwningUse(Expression Value, UseKind Kind, string Destination);

/// <summary>
/// Each place in a body where a value is taken to be owned, so that what it names moves into its destination
/// (ownership-v3 Requirements 2, 8.7 and 9): a binding, slot or replace that owns what it is given, an argument an
/// <c>owned</c> or .NET parameter takes, a receiver <see cref="Consumers"/> consumes, a return, an element of an owned
/// tuple, a tuple a deconstruction or spread takes apart, a value a <c>with</c> binding takes, and a scrutinee <c>is owned</c> moves. Locals whose tier is inferred count once inference has made them owned.
/// </summary>
internal static class OwningUses
{
    public static IReadOnlyList<OwningUse> Of(object root, LocalOwnership locals, ThisTiers tiers, CloneDerivation clones, TypeInterner? interner)
    {
        var uses = new List<OwningUse>();
        var parents = OwnershipAnalyzer.Parents(root);
        var referents = OwnedTargets.Referents(root);

        foreach(var node in BodyWalker.DescendantsAndSelf(root))
        {
            switch(node)
            {
                case LocalDeclarationStatement { Local: { IsRef: false } local, Initializer: { } value } when Owns(local, locals, clones):
                    uses.Add(new OwningUse(value, UseKind.Store, $"owned binding '{local.Name}'"));
                    break;

                case TupleDeconstructionStatement deconstruction when OwnershipAnalyzer.Unwrapped(LocalOwnership.Taken(deconstruction)) is TupleLiteralExpression tuple:
                    for(var i = 0; i < tuple.Elements.Count && i < deconstruction.Targets.Count; i++)
                    {
                        if(deconstruction.Targets[i] is { IsRef: false } target && Owns(target, locals, clones))
                        {
                            uses.Add(new OwningUse(tuple.Elements[i], UseKind.Store, $"owned binding '{target.Name}'"));
                        }
                    }

                    break;

                case AssignmentExpression assignment:
                    foreach(var (target, value) in Deconstructions.Pairs(assignment))
                    {
                        if(Destination(target, locals, referents, clones) is { } destination)
                        {
                            uses.Add(new OwningUse(value, UseKind.Store, destination));
                        }
                    }

                    break;

                case ReplaceExpression { IsTake: false } replace when OwnedTypes.IsOwnedValue(replace.Slot.Type, clones):
                    uses.Add(new OwningUse(replace.Value, UseKind.Store, $"the slot '{OwnershipFlow.Spelled(replace.Slot) ?? "it replaces"}'"));
                    break;

                case ObjectInitializerAssignment { IsTargetFailed: false, Add: null, Member: var member } entry
                    when OwnedProvenance.OwnershipOf(member, holder: null, clones) == OwnershipKind.Owned
                        || (member is PropertyResult { Property: var property } && ForeignMembers.Is(property)):
                    uses.Add(new OwningUse(entry.Value, UseKind.Store, $"the member '{entry.MemberName}'"));
                    break;

                case ReturnStatement { IsRef: false, Value: { } value } when OwnedTypes.IsOwnedValue(value.Type, clones):
                    uses.Add(new OwningUse(value, UseKind.Return, "the result"));
                    break;

                case TupleLiteralExpression literal when OwnedDestinations.Builds(literal, parents, clones):
                    uses.AddRange(literal.Elements.Where(element => OwnedTypes.IsOwnedValue(element.Type, clones))
                        .Select(element => new OwningUse(element, UseKind.Element, "an owned tuple")));
                    break;

                case WithBlockStatement { Binding: { IsRef: false } binding, Value: var installed } scope when OwnedTypes.IsOwnedValue(binding.Type, clones)
                    && binding.Ownership is not (OwnershipKind.Borrowed or OwnershipKind.Frozen) && !locals.IsView(scope.Value):
                    uses.Add(new OwningUse(installed, UseKind.Install, $"the 'with' binding '{binding.Name}'"));
                    break;

                case IsPatternExpression or SwitchExpression:
                    uses.AddRange(PatternBindings.Sites([node]).Where(PatternBindings.Takes)
                        .Select(site => new OwningUse(site.Scrutinee, UseKind.Pattern, $"the pattern variable '{site.Binding.Name}'")));
                    break;

                case InvocationExpression invocation when Consumers.Receiver(invocation, tiers, clones) is { } receiver:
                    uses.Add(new OwningUse(receiver, UseKind.Receiver, $"the receiver of '{invocation.Method!.Name}'"));
                    break;
            }

            uses.AddRange(Deconstructions.Splits(node).Where(split => OwnedTypes.IsOwnedValue(split.Type, clones))
                .Select(split => new OwningUse(split, UseKind.Split, "the deconstruction that takes it apart")));

            if(CallArguments.Of(node, clones) is { } pairs)
            {
                uses.AddRange(pairs.Where(pair => pair.Taken is { Ownership: OwnershipKind.Owned, IsRef: false })
                    .Select(pair => new OwningUse(pair.Argument, UseKind.Argument, pair.Converted ? "the copy its conversion makes" : $"owned parameter '{pair.Parameter.Name}'")));
                uses.AddRange(OwnedDestinations.ConsumedSpreads(node, pairs, interner)
                    .Select(spread => new OwningUse(spread.Operand, UseKind.Split, "the call its spread fills")));
            }
        }

        return uses;
    }

    private static string? Destination(Expression target, LocalOwnership locals, Func<LocalVariable, Expression?> referents, CloneDerivation clones)
    {
        return target switch
        {
            LocalReferenceExpression { Local: { IsRef: false } local } when Owns(local, locals, clones) => $"owned binding '{local.Name}'",
            LocalReferenceExpression { Local.IsRef: true } => OwnedTargets.Of(target, local => Owns(local, locals, clones), referents, clones)?.Destination,
            FieldReferenceExpression or MemberAccessExpression when OwnedSlots.IsOwned(target) => $"owned field '{OwnershipFlow.Spelled(target) ?? "it"}'",
            ThisExpression when OwnedTypes.IsOwnedValue(target.Type, clones) => "'this'",
            _ when ThisTiers.OwnedSlot(target) is not null || ForeignMembers.Setter(target) is not null => $"'{OwnershipFlow.Spelled(target) ?? "the location"}'",
            _ => null,
        };
    }

    private static bool Owns(LocalVariable local, LocalOwnership locals, CloneDerivation clones)
    {
        return DeclarationTiers.Honoured(local, clones) == OwnershipKind.Owned
            || (LocalOwnership.IsCandidate(local, clones) && !locals.Failed(local) && locals.Of(local) == ThisTier.Owned);
    }
}