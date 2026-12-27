using System.Collections.Immutable;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Ownership;

internal enum Nesting
{
    None,

    Function,

    Task,
}

internal sealed record CheckedBody(object Member, ImmutableArray<object> Roots, Holder This)
{
    public object? Body { get; init; }

    public ImmutableArray<LocalVariable> Parameters { get; init; } = [];

    public ImmutableArray<ContextRead> Reads { get; init; } = [];

    public BodyResult? Returns { get; init; }

    public object? Initializes { get; init; }

    public IMistType? StoredType { get; init; }

    public Nesting Nesting { get; init; }
}

internal readonly record struct Found<TRefusal>(FlowStep Step, TRefusal Refusal);

internal sealed record BodyFindings(
    OwnershipAnnotation Annotation,
    ImmutableArray<Found<Refusal>> Uses,
    ImmutableArray<Found<RowRefusal>> Rows,
    ImmutableArray<(LocalVariable Local, Refusal Refused)> Untiered,
    MemberSignature Proved,
    ImmutableArray<Expression> UnfreshReturns,
    BodyView View);

/// <summary>
/// The one routine that checks one member's body (ownership-v3 design, "One walk"): it walks the roots in order,
/// each from the state the one before ended in, and runs the walk again while a local's Tier is still being
/// found. It reports nothing and reads no body but the one it is handed. What the body proved counts the action
/// each use asks for, whatever holder the run was given, so the pass that tries a level learns what the body
/// needs from a run that refused it (Requirement 21.6). A constructor's chain call stands at no step of a graph,
/// so the uses function is asked for it as the Run step of the constructor itself, between the last chain
/// argument and the block. In a nested body a use of an enclosing Place is a need of that Place's root. The row
/// where the body is created judges what holds it, so here it is walked as its owner's use, from Live: the uses
/// of one call still refuse each other, and a move still refuses what follows it.
/// </summary>
internal static class BodyCheck
{
    private static readonly ThisTier[] LeastFirst = [ThisTier.ReadonlyRef, ThisTier.Frozen, ThisTier.Borrowed, ThisTier.Owned];
    private static readonly Holder[] WeakestFirst = [Holder.ReadonlyRef, Holder.Frozen, Holder.Borrowed, Holder.BorrowedRef, Holder.Owner];

    public static BodyFindings Check(FlowGraphs flowGraphs,
        CheckedBody body, Signatures signatures, CloneDerivation clones,
        Func<FlowStep, BodyView, ImmutableArray<Call>>? uses = null, Func<object, FlowGraph>? graphs = null)
    {
        var made = uses ?? Made;
        var graphOf = graphs ?? flowGraphs.GraphOf;
        var flows = body.Roots.Select(root => (Root: root, Graph: graphOf(root))).ToList();
        FlowStep? chain = body.Member is Constructor { ChainKind: not ConstructorChainKind.None } chaining && body.Body is not null
            ? new FlowStep(FlowStepKind.Run, chaining)
            : null;
        var steps = flows.SelectMany(flow => flow.Graph.Blocks).SelectMany(block => block.Steps).Concat(chain is { } call ? [call] : []).Distinct().ToList();
        var tiers = new BodyTiers(body);
        var shape = BodyView.Over(flowGraphs, body.Roots, tiers.Of, body.This, signatures, clones) with
        {
            Body = body.Body,
            ReadCondition = (body.Member as Indexer)?.ReadCondition,
            SlotIndex = SlotIndices.Resolve(flowGraphs, flows, steps),
            Parameters = body.Parameters,
            Receiver = body is { This: Holder.Owner, Nesting: Nesting.None, Member: Method taking } ? OwnedReceivers.Declared(flowGraphs, taking) : null,
            InConstructor = body.Member is Constructor,
            ReturnsWholeLoan = body.Member is Method { ReturnsWholeLoan: true },
            ReturnedLoan = body.Member is Method { ReturnedLoanParameter: { } source } ? body.Parameters[source] : null,
            Returns = body.Returns,
            Initializes = body.Initializes,
            StoredType = body.StoredType,
        };

        var entry = OwnershipState.Empty;
        if(body.Member is Method method && method.EmptyStorageConditions.Count > 0)
        {
            entry = entry.WithSlotFacts([.. method.EmptyStorageConditions.Select(condition =>
                new SlotFact(BodyView.ThisPlace.Field(condition.Field), body.Parameters[condition.IndexParameter])).SelectMany(slot => new[] { slot, slot with { RequiresVoid = false } })]);
        }

        if(body.This == Holder.Dropping && body.Member is Method { DeclaringType: { } owner } drop)
        {
            foreach(var field in OwnedTypes.RetainedBackingFields(owner, clones))
            {
                var storage = BodyView.ThisPlace.Field(field);
                var mode = (BorrowedElements.InArray(field.Type) ?? BorrowedElements.Lease(field.Type))!.Ownership;
                var action = Levels.OfArgument(ParameterModifier.ForQualification(mode))!.Value;
                var tier = OwnershipTable.Granted(action)!.Value;
                entry = entry.After(new Use(new Place(field), tier, action, drop, new RetainedBy(storage, tier)));
            }
        }

        while(true)
        {
            var view = shape with { Context = tiers.Context };
            var raw = steps.ToDictionary(step => step, step => made(step, view));
            tiers.Record(raw);

            if(tiers.Settle(view))
            {
                continue;
            }

            var walked = body.Nesting == Nesting.None ? raw : raw.ToDictionary(pair => pair.Key, pair => AsTheOwner(pair.Value, body, tiers));
            var dropReads = new List<Use>();
            var (refused, rows) = Walk(flows, chain, body.Body, walked, view, entry, dropReads.Add);

            if(tiers.Charge(refused.Select(found => found.Refusal), view))
            {
                continue;
            }

            var annotation = new OwnershipAnnotation(
                tiers.Inferred,
                body.Roots.SelectMany(Within).OfType<CloneExpression>().ToImmutableDictionary(clone => clone, clone => UsesTable.IsCloneCall(clone, view)))
            {
                SwitchFieldOwners = steps.Where(step => step.Kind == FlowStepKind.EndSelection).Select(step => (SwitchExpression)step.Node)
                    .Select(choice => (Choice: choice, Owner: UsesTable.SwitchFieldOwner(choice, view))).Where(held => held.Owner is not null)
                    .ToImmutableDictionary(held => held.Choice, held => held.Owner!),
            };

            var (allFresh, unfresh) = UsesTable.ReturnFreshness(view);
            var unconditional = raw.Values.SelectMany(calls => calls).SelectMany(used => used.Uses).Where(use => use.DropTargets.IsEmpty);
            var proved = Proved(body, tiers, unconditional.Concat(dropReads), view.Order) with { ReturnsFresh = allFresh };

            return new BodyFindings(annotation, refused, rows, [.. tiers.Untiered], proved, unfresh, view);
        }
    }

    private static ImmutableArray<Call> Made(FlowStep step, BodyView view)
    {
        return step.Node is Constructor chaining ? UsesTable.Chained(chaining, view) : UsesTable.Of(step, view);
    }

    private static (ImmutableArray<Found<Refusal>> Uses, ImmutableArray<Found<RowRefusal>> Rows) Walk(
        List<(object Root, FlowGraph Graph)> flows, FlowStep? chain, object? body, Dictionary<FlowStep, ImmutableArray<Call>> calls, BodyView view, OwnershipState entry, Action<Use> dropRead)
    {
        var walk = new OwnershipWalk(step => calls[step], view.Order);
        var uses = new List<Found<Refusal>>();
        // The graph includes declarations in unreachable blocks, and their capture restrictions need no entering state.
        var rows = calls.SelectMany(pair => pair.Value.SelectMany(call => call.Refused)
            .Where(IsCapture)
            .Select(refusal => new Found<RowRefusal>(pair.Key, refusal))).ToList();
        var state = entry;

        void judge(OwnershipState entering, FlowStep step)
        {
            var judged = walk.Judge(entering, step, dropRead);
            uses.AddRange(judged.Uses.Select(refusal => new Found<Refusal>(step, refusal)));
            rows.AddRange(judged.Rows.Where(refusal => !IsCapture(refusal)).Select(refusal => new Found<RowRefusal>(step, refusal)));
        }

        foreach(var (root, graph) in flows)
        {
            if(chain is { } chained && ReferenceEquals(root, body))
            {
                judge(state, chained);
                state = walk.Transfer(state, chained);
            }

            var solution = FlowSolution<OwnershipState>.Solve(graph, walk, state);
            solution.Replay(judge);
            state = solution.ReachesExit ? solution.AtExit : state;
        }

        return ([.. uses.OrderBy(found => view.Order(found.Refusal.Use.At))], [.. rows.OrderBy(found => view.Order(found.Refusal.At))]);
    }

    private static bool IsCapture(RowRefusal refusal)
    {
        return refusal is { Reason: RowReason.Captured } or { Reason: RowReason.PendingTaskEscapes, Escape.Action: "capture" };
    }

    private static bool Encloses(CheckedBody body, BodyTiers tiers, Use use)
    {
        return body.Nesting != Nesting.None && (use.Place.Root is LocalVariable local
            ? !body.Parameters.Contains(local) && !tiers.Declares(local)
            : body.Nesting == Nesting.Task && ReferenceEquals(use.Place.Root, BodyView.ThisRoot));
    }

    private static ImmutableArray<Call> AsTheOwner(ImmutableArray<Call> calls, CheckedBody body, BodyTiers tiers)
    {
        return [.. calls.Select(call => call with { Uses = [.. call.Uses.Select(use => Encloses(body, tiers, use) ? use with { Holder = Holder.Owner } : use)] })];
    }

    private static MemberSignature Proved(CheckedBody body, BodyTiers tiers, IEnumerable<Use> made, Func<object, int> order)
    {
        var level = ThisTier.None;
        var reads = new Dictionary<IMistType, Holder>(ReferenceEqualityComparer.Instance);
        var through = new Dictionary<IMistType, (object Member, int At)>(ReferenceEqualityComparer.Instance);
        var needed = new List<Need>();

        foreach(var use in made)
        {
            if(Encloses(body, tiers, use))
            {
                needed.Add(Needed(use, tiers));
                continue;
            }

            var asked = tiers.Asked(use);

            foreach(var (root, depth) in tiers.Origins(use.Place))
            {
                if(BodyView.IsReceiver(root))
                {
                    var needs = LeastFirst.FirstOrDefault(tier => OwnershipTable.HolderAllows(Held(tier), asked, depth), ThisTier.ReadonlyRef);
                    level = needs > level ? needs : level;
                }
                else if(root is Installed { Scope: IMistType read })
                {
                    var changes = !OwnershipTable.HolderAllows(Holder.Frozen, asked, depth) && OwnershipTable.HolderAllows(Holder.Borrowed, asked, depth);
                    reads[read] = changes || reads.GetValueOrDefault(read, Holder.Frozen) == Holder.Borrowed ? Holder.Borrowed : Holder.Frozen;

                    if(use.For is ReadThrough { Member: { } member } && order(use.At) is var at && (!through.TryGetValue(read, out var first) || at < first.At))
                    {
                        through[read] = (use.At is AsyncBlockExpression ? use.At : member, at);
                    }
                }
            }
        }

        return new MemberSignature(
            level,
            [.. reads.Select(read => new ContextRead(read.Key, read.Value, Declares(body.Member, read.Key) ? body.Member : through.TryGetValue(read.Key, out var first) ? first.Member : null))],
            ReturnsFresh: false,
            [.. needed.GroupBy(need => (need.Of, need.AsLeaseArgument)).Select(group => group.MinBy(need => need.Tier))]);
    }

    private static bool Declares(object member, IMistType read)
    {
        return member is Method declared && declared.ContextBindingsList.Exists(binding => ContextKeys.Same(binding.ContextType, read));
    }

    private static Need Needed(Use use, BodyTiers tiers)
    {
        var lent = use is { Role: UseRole.Receiver, Action: UseAction.Read or UseAction.Write } || (OwnershipTable.Granted(use.Action) is not null && !tiers.IsToAName(use));
        var tier = WeakestFirst.FirstOrDefault(holder => OwnershipTable.HolderAllows(holder, use.Action, use.Place.Path.Length), Holder.Owner);

        return new Need(new Place(use.Place.Root), tier, lent);
    }

    internal static Holder Held(ThisTier level)
    {
        return level switch
        {
            ThisTier.Owned => Holder.Owner,
            ThisTier.Borrowed => Holder.Borrowed,
            ThisTier.Frozen => Holder.Frozen,
            _ => Holder.ReadonlyRef,
        };
    }

    private static IEnumerable<object> Within(object root)
    {
        var pending = new Stack<object>([root]);

        while(pending.TryPop(out var node))
        {
            yield return node;

            if(node is LambdaExpression or LocalFunctionStatement or AsyncBlockExpression)
            {
                continue;
            }

            foreach(var child in BodyWalker.ChildrenOf(node))
            {
                pending.Push(child);
            }
        }
    }
}