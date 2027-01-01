using System.Collections.Immutable;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Ownership;

/// <summary>
/// The rows that make a task or a function value. A nested body reaches them as its signature and is never
/// walked here: what it needs of an enclosing name is judged where the body is created, and each need is
/// reported once, there (ownership-v3 design, "A nested body"). So a local function's needs are refused where
/// it is declared, and a function value made from it adds only what making a value captures: <c>this</c> and
/// what the body reads from context.
/// </summary>
internal static partial class UsesTable
{
    private static Row[] Nested()
    {
        return
        [
            Row.For<AsyncExpression>((node, view) => node.IsLift ? Yielded(node, view) : Operand(node.Operand, view), (node, _, view) => Lifting(node, view)),
            Row.For<AsyncBlockExpression>(Yielded, (node, _, view) => Spawning(node, view)),
            Row.For<LambdaExpression>(
                (_, _) => Stands.Copy,
                (node, step, view) => step.Kind == FlowStepKind.Introduce
                    ? Introducing(step)
                    : Refusing([.. Needed(view.Signatures.Of(node), node, view), .. Kept(view.Signatures.Of(node), node, view)])),
            Row.For<FunctionReferenceExpression>((_, _) => Stands.Copy, (node, _, view) => Naming(node, node.Receiver, [node.Method], view)).PreservingGuardsOnEvaluation(),
            Row.For<MethodGroupExpression>((_, _) => Stands.Copy, (node, _, view) => Naming(node, node.Receiver, node.Candidates, view)).PreservingGuardsOnEvaluation(),
            Row.For<LocalFunctionStatement>(
                (_, _) => Stands.Nothing,
                (node, step, view) => step.Kind == FlowStepKind.Introduce
                    ? Introducing(step)
                    : Refusing(Needed(view.Signatures.Of(node.Function), node, view).Where(refused => !ReferenceEquals(refused.Subject, BodyView.ThisRoot)))),
            Row.For<WithBlockStatement>((_, _) => Stands.Nothing, (node, step, view) => step.Kind == FlowStepKind.Run ? Installing(node, view) : []),
        ];
    }

    // The steps under the operand are read off the operand's own graph, so the builder stays the one place that
    // says which node carries which step. A lambda and an async block inside it are graphs of their own there.
    // Under a functor that lifts, the whole operand runs in the task, so the lifted call's own Grants are made
    // here with the nested ones and not by the call: the task holds one Grant of each enclosing Place, the
    // strongest any of them asked for, as an async block's task does. The operand is that task's full expression,
    // so what it made ends here and not with the enclosing statement, and what those ends read from context is
    // the task's to hold as well (ownership-v3 design, "What the store rows and the merged table asked").
    private static ImmutableArray<Call> Lifting(AsyncExpression node, BodyView view)
    {
        var path = Produced(node.Operand, view)!;
        var hold = HoldOf(node.Operand, path);
        var atOnce = ReferenceEquals(hold, node.Operand);
        var inside = Graphed(node.Operand, intoLifts: true).ToHashSet(ReferenceEqualityComparer.Instance);
        var held = new List<Use>();
        var refused = new List<RowRefusal>();

        foreach(var step in FlowGraphBuilder.Build(node.Operand).Blocks.SelectMany(block => block.Steps))
        {
            var own = ReferenceEquals(step.Node, node.Operand);
            var inTask = node.IsLift || !own;
            var onlyHere = own && step.Kind == FlowStepKind.End;

            if(step.Kind == FlowStepKind.Leave || (step.Kind == FlowStepKind.End && !node.IsLift))
            {
                continue;
            }

            foreach(var use in Of(step, view).SelectMany(made => made.Uses).Where(use => IsEnclosing(use.Place, view) && !IsDeclaredIn(inside, use.Place, view)))
            {
                var lent = InPlace(use) ? use with { Action = RunOn(use.Action == UseAction.Write, pending: true) } : use;

                if(OwnershipTable.Granted(lent.Action) is null || (inTask && lent.Until is not null))
                {
                    refused.Add(new RowRefusal(RowReason.Captured, use.At, use.Place.Root));
                }
                else if(inTask && (onlyHere || !atOnce))
                {
                    held.Add(lent with { Until = atOnce ? null : hold });
                }
            }
        }

        if(hold is null && held.Count > 0)
        {
            refused.Add(EscapingTask(node, Lending.By(held[0]), EscapingThrough(path)));
        }

        ImmutableArray<Use> granted = node.IsLift ? [.. held.GroupBy(use => use.Place).Select(asked => asked.MaxBy(use => use.Action))] : [.. held];
        ImmutableArray<Place> made = node.IsLift && view.IsOwnedValue(node.Type) ? [new Place(node)] : [];
        ImmutableArray<Call> task = granted.IsEmpty && refused.Count == 0 && made.IsEmpty ? [] : [new Call { Uses = granted, Starts = made, Refused = [.. refused.Distinct()] }];

        return node.IsLift
            ? [.. task, .. Finished(node.Operand, view).Select(ended => ended with { Uses = [.. ended.Uses.Where(use => use.Action == UseAction.End)] })]
            : task;
    }

    private static ImmutableArray<Call> Spawning(AsyncBlockExpression node, BodyView view)
    {
        var signature = view.Signatures.Of(node);
        var path = Produced(node, view)!;
        var hold = HoldOf(node, path);
        var until = ReferenceEquals(hold, node) ? null : hold;
        var uses = new List<Use>();
        var refused = new List<RowRefusal>();

        foreach(var need in signature.Needs)
        {
            if(need.AsLeaseArgument && Lends(need.Tier) is { } lent)
            {
                var lender = Named(node, need.Of is Place place ? place : new Place(need.Of), view);

                uses.Add(new Use(lender, view.HolderOf(lender), lent, node, until));
            }
            else
            {
                refused.AddRange(Capture(need.Of, node, view, byFunction: false));
            }
        }

        uses.AddRange(ContextArguments(signature, node, view).Select(use => use with { Until = until, For = use.For is ReadThrough { Member: null } bare ? bare with { Member = node } : use.For }));

        if(hold is null && uses.Count > 0)
        {
            refused.Add(EscapingTask(node, Lending.By(uses[0]), EscapingThrough(path)));
        }

        ImmutableArray<Place> made = view.IsOwnedValue(node.Type) ? [new Place(node)] : [];

        return uses.Count == 0 && refused.Count == 0 && made.IsEmpty ? [] : [new Call { Uses = [.. uses], Starts = made, Refused = [.. refused.Distinct()] }];
    }

    private static ImmutableArray<Call> Naming(Expression node, Expression? receiver, IReadOnlyList<Method> candidates, BodyView view)
    {
        if(view.Taker(node) is InvocationExpression { Method: not null } call && ReferenceEquals(call.Receiver, node))
        {
            return [];
        }

        if(candidates.Any(method => (method.SourceDeclaration ?? method) is { EmptyStorageConditions.Count: > 0 } or { ReturnedLoanParameter: not null } || method.ParametersList.Any(parameter => parameter.IsRetainedByReceiver)))
        {
            return [RetainedRefusal(node, "a function value cannot carry this storage or returned-loan contract")];
        }

        var written = receiver is null ? default : Operand(receiver, view);
        var refused = new List<RowRefusal>();

        if(receiver is not null && ((view.IsOwnedValue(receiver.Type) && written.As is StandsAs.Places or StandsAs.Temporary)
            || written.Places.Any(place => !place.IsField && (IsEnclosing(place, view)
                || (place.Root is LocalVariable && LendingConvention.LocatedStruct(receiver.Type))))))
        {
            var place = written.Places[0];
            var hasAlternatives = written.Places.Length > 1;

            refused.Add(new RowRefusal(RowReason.Captured, receiver, place.Root,
                CapturedField: !hasAlternatives && place.IsField ? place : null, HasReceiverAlternatives: hasAlternatives));
        }
        else if(receiver is not null && LenderOf(receiver, view) is { } lender)
        {
            refused.Add(EscapingTask(receiver, lender, "capture"));
        }

        foreach(var method in candidates)
        {
            var signature = view.Signatures.Of(method);
            var local = method is { DeclaringType: null, DeclaringBlock: null };

            if(receiver is null && method is { Modifiers.IsStatic: false, DeclaringBlock.Receiver: { } self })
            {
                refused.AddRange(Capture(self, node, view, byFunction: true));
            }
            else if(receiver is null && !local && ThisOf(method.Modifiers.IsStatic, method.DeclaringType, node, view) is not null)
            {
                refused.AddRange(Capture(BodyView.ThisRoot, node, view, byFunction: true));
            }

            refused.AddRange(Kept(ReadAt(local ? signature : signature with { Level = ThisTier.None }, method, node), node, view));
        }

        return Takes.After([written], [.. Refusing(refused)]);
    }

    private static ImmutableArray<Call> Introducing(FlowStep step)
    {
        return step.Variable is { } introduced ? [new Call { Starts = [new Place(introduced)] }] : [];
    }

    private static ImmutableArray<Call> Refusing(IEnumerable<RowRefusal> refused)
    {
        ImmutableArray<RowRefusal> once = [.. refused.Distinct()];

        return once.IsEmpty ? [] : [new Call { Refused = once }];
    }

    private static IEnumerable<RowRefusal> Needed(MemberSignature signature, object at, BodyView view)
    {
        return signature.Needs.SelectMany(need => Capture(need.Of, at, view, byFunction: true));
    }

    private static IEnumerable<RowRefusal> Kept(MemberSignature signature, object at, BodyView view)
    {
        var read = signature.Reads.Where(read => view.IsOwnedValue(read.Type)).Select(read => new RowRefusal(RowReason.Captured, at, read.Type));

        return signature.Level == ThisTier.None ? read : [.. Capture(BodyView.ThisRoot, at, view, byFunction: true), .. read];
    }

    private static IEnumerable<RowRefusal> Capture(object of, object at, BodyView view, bool byFunction)
    {
        var root = of is Place place ? place.Root : of;

        if(byFunction && root is LocalVariable task && PendingLender(task, at, view) is { } lender)
        {
            return [EscapingTask(at, lender, "capture")];
        }

        return IsEnclosing(new Place(root), view) ? [new RowRefusal(RowReason.Captured, at, root)] : [];
    }

    private static bool IsEnclosing(Place place, BodyView view)
    {
        return place.Root is Installed || ReferenceEquals(place.Root, BodyView.ThisRoot) || (place.Root is LocalVariable local && LocalTiers.Applies(local, view.TierOf(local), view.Clones, name => BoundFromLease(name, view)));
    }

    private static bool IsDeclaredIn(HashSet<object> nodes, Place place, BodyView view)
    {
        return place.Root is LocalVariable local && view.DeclarationOf(local) is { } declared && nodes.Contains(declared);
    }

    private static bool InPlace(Use use)
    {
        return use is { Role: UseRole.Receiver, Action: UseAction.Read or UseAction.Write };
    }
}