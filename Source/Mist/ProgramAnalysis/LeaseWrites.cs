using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis;

internal sealed record LeaseWrite(Expression Location, string Action);

internal sealed record ReadingLease(string Lease, string Tier);

/// <summary>
/// The writes through a reference that a <c>frozen</c> or <c>readonly ref</c> lease forbids (ownership-system: a reading lease
/// changes nothing it lends): a store, a compound assignment or increment, an exchange operand and a writable <c>ref</c> to a
/// field at any depth below the lease. A path is followed from the field written to the binding it starts at, through a
/// type-test pattern variable to its scrutinee, through a <c>with</c> view to the value it installs, and through a writable
/// <c>ref</c> local to the binding it aliases. What another rule answers is left to it: the declared tier of <c>this</c>
/// (MIST0232), a setter (MIST0231), a slot borrow (MIST0576), a store through a <c>readonly ref</c> parameter (MIST0252), a
/// candidate local whose inference failed (MIST0569), and an exchange of an owned value, whose operands must be owning slots.
/// </summary>
internal sealed class LeaseWrites
{
    private readonly Dictionary<LocalVariable, Expression> views = new(ReferenceEqualityComparer.Instance);
    private readonly LocalOwnership locals;
    private readonly ThisTiers tiers;
    private readonly object? root;

    public LeaseWrites(object root, ThisTiers tiers)
    {
        this.root = root;
        this.tiers = tiers;
        locals = LocalOwnership.For(root);

        foreach(var node in BodyWalker.DescendantsAndSelf(root))
        {
            switch(node)
            {
                case WithBlockStatement { Binding: { } binding, Value: var installed } when locals.IsView(installed):
                    views[binding] = installed;
                    break;
                case IsPatternExpression test:
                    Bind(test.Scrutinee, test.Pattern);
                    break;
                case SwitchExpression choice:
                    foreach(var arm in choice.Arms)
                    {
                        Bind(choice.Scrutinee, arm.Pattern);
                    }

                    break;
            }
        }
    }

    public static IEnumerable<LeaseWrite> Of(object node, object? member, CloneDerivation clones)
    {
        switch(node)
        {
            case AssignmentExpression assignment:
                var take = Exchanges.TakeOf(assignment) is not null;
                foreach(var (target, _) in Deconstructions.Pairs(assignment))
                {
                    if(!(take && OwnedTypes.IsOwnedValue(target.Type, clones)) && !StoreOnReadonlyParameter(target))
                    {
                        yield return new LeaseWrite(target, take ? "take into" : "assign to");
                    }
                }

                break;

            case CompoundAssignmentExpression compound when !StoreOnReadonlyParameter(compound.Target):
                yield return new LeaseWrite(compound.Target, compound.IncrementForm == IncrementForm.None ? "assign to" : "increment");
                break;

            case SwapExpression or ReplaceExpression:
                var action = node switch
                {
                    SwapExpression => "swap",
                    ReplaceExpression { IsTake: true } => "take from",
                    _ => "replace",
                };

                foreach(var written in Exchanges.Written(node).Where(written => !OwnedTypes.IsOwnedValue(written.Type, clones) && !StoreOnReadonlyParameter(written)))
                {
                    yield return new LeaseWrite(written, action);
                }

                break;

            case LocalDeclarationStatement { Local: { IsRef: true, IsReadonly: false }, Initializer: { } aliased }:
                yield return new LeaseWrite(aliased, "take a writable ref to");
                break;

            case ReturnStatement { IsRef: true, Value: { } returned } when member is not Method { Modifiers.ReturnsReadonlyRef: true }:
                yield return new LeaseWrite(returned, "take a writable ref to");
                break;

            case InvocationExpression { Parameters: { } parameters } call:
                foreach(var argument in Lent(call.Arguments, parameters, call.Signature))
                {
                    yield return argument;
                }

                break;

            case NewExpression { Constructor: { } constructor } creation:
                foreach(var argument in Lent(creation.Arguments, constructor.ParametersList, constructor))
                {
                    yield return argument;
                }

                break;
        }
    }

    public ReadingLease? Through(Expression location)
    {
        var current = OwnershipAnalyzer.Unwrapped(SlotBorrowArguments.Location(location));
        var below = false;
        var seen = new HashSet<LocalVariable>(ReferenceEqualityComparer.Instance);

        while(true)
        {
            switch(current)
            {
                case MemberAccessExpression { Member: FieldResult { Field.Modifiers.IsStatic: false }, Receiver: var receiver }:
                    below = true;
                    current = OwnershipAnalyzer.Unwrapped(receiver);
                    continue;

                case LocalReferenceExpression { Local: var local } reference when below && seen.Add(local):
                    if(Held(local) is { } lease)
                    {
                        return lease;
                    }

                    if(Viewed(local, reference) is not { } viewed)
                    {
                        return null;
                    }

                    current = OwnershipAnalyzer.Unwrapped(viewed);
                    continue;

                default:
                    return null;
            }
        }
    }

    private ReadingLease? Held(LocalVariable local)
    {
        if(locals.IsReceiver(local) || ThisPlaces.OriginOf(local) is not null || !OwnedTypes.IsOwnedType(local.Type, OwnedSlots.Clones))
        {
            return null;
        }

        var tier = RootTiers.Of(local, locals, tiers) switch
        {
            RootTier.Frozen => "frozen",
            RootTier.ReadonlyRef or RootTier.Copied => "readonly ref",
            _ => null,
        };

        return tier is null ? null : new ReadingLease($"{tier} {(local.Parameter is null ? "local" : "parameter")} '{local.Name}'", tier);
    }

    private Expression? Viewed(LocalVariable local, LocalReferenceExpression reference)
    {
        if(views.TryGetValue(local, out var viewed))
        {
            return viewed;
        }

        return local is { IsRef: true, IsReadonly: false, Parameter: null } && RefAliases.Of(reference, root).ToList() is [{ Root: LocalReferenceExpression aliased, Path.Length: 0 }]
            ? aliased
            : null;
    }

    private void Bind(Expression scrutinee, Pattern pattern)
    {
        switch(pattern)
        {
            case TypeTestPattern { Binding: { } binding, MovesScrutinee: false }:
                views[binding] = scrutinee;
                break;
            case ConjunctionPattern conjunction:
                foreach(var operand in conjunction.Operands)
                {
                    Bind(scrutinee, operand);
                }

                break;
        }
    }

    private static IEnumerable<LeaseWrite> Lent(IReadOnlyList<Expression> arguments, IReadOnlyList<Parameter> parameters, Method? callee)
    {
        for(var i = 0; i < arguments.Count && i < parameters.Count; i++)
        {
            if(PositionDecision.WritableArgument(parameters[i].Modifier) is not null && !SlotBorrowArguments.IsSlotBorrow(parameters[i], callee))
            {
                yield return new LeaseWrite(arguments[i], "take a writable ref to");
            }
        }
    }

    private static bool StoreOnReadonlyParameter(Expression target)
    {
        return target is MemberAccessExpression { Member: FieldResult, Receiver: var receiver } && ReadonlyParameterReceivers.RootOf(receiver) is not null;
    }
}