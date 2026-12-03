using System.Collections.Immutable;
using Mist.ProgramAnalysis.Flow;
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
            Row.For<FunctionReferenceExpression>((_, _) => Stands.Copy, (node, _, view) => Naming(node, node.Receiver, [node.Method], view)),
            Row.For<MethodGroupExpression>((_, _) => Stands.Copy, (node, _, view) => Naming(node, node.Receiver, node.Candidates, view)),
            Row.For<LocalFunctionStatement>(
                (_, _) => Stands.Nothing,
                (node, step, view) => step.Kind == FlowStepKind.Introduce
                    ? Introducing(step)
                    : Refusing(Needed(view.Signatures.Of(node.Function), node, view).Where(refused => !ReferenceEquals(refused.Subject, BodyView.ThisRoot)))),
            Row.For<WithBlockStatement>((_, _) => Stands.Nothing, (node, step, view) => step.Kind == FlowStepKind.Run ? Installing(node, view) : []),
        ];
    }

    private static ImmutableArray<Call> Lifting(AsyncExpression node, BodyView view)
    {
        var ran = node.Operand is NewExpression { Initializer.Count: > 0 } ? FlowStepKind.Run : FlowStepKind.Evaluate;
        ImmutableArray<RowRefusal> refused =
        [
            .. Of(new FlowStep(ran, node.Operand), view).SelectMany(made => made.Uses)
                .Where(use => OwnershipTable.Granted(use.Action) is null && !InPlace(use) && IsEnclosing(use.Place, view))
                .Select(use => new RowRefusal(RowReason.Captured, use.At, use.Place.Root))
                .Distinct(),
        ];
        ImmutableArray<Place> made = node.IsLift && view.IsOwnedValue(node.Type) ? [new Place(node)] : [];

        return refused.IsEmpty && made.IsEmpty ? [] : [new Call { Starts = made, Refused = refused }];
    }

    private static ImmutableArray<Call> Spawning(AsyncBlockExpression node, BodyView view)
    {
        var signature = view.Signatures.Of(node);
        var hold = HoldOf(node, view);
        var until = ReferenceEquals(hold, node) ? null : hold;
        var uses = new List<Use>();
        var refused = new List<RowRefusal>();

        foreach(var need in signature.Needs)
        {
            if(need.AsLeaseArgument && need.Tier is not (Holder.Owner or Holder.Dropping))
            {
                var lender = Named(node, need.Of is Place place ? place : new Place(need.Of), view);

                uses.Add(new Use(lender, view.HolderOf(lender), Lending(need.Tier), node, until));
            }
            else
            {
                refused.AddRange(Capture(need.Of, node, view, byFunction: false));
            }
        }

        uses.AddRange(ContextArguments(signature, node, view).Select(use => use with { Until = until }));

        if(hold is null && uses.Count > 0)
        {
            refused.Add(new RowRefusal(RowReason.PendingTaskEscapes, node));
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

        var written = receiver is null ? default : Operand(receiver, view);
        var refused = new List<RowRefusal>();

        if(receiver is not null && view.IsOwnedValue(receiver.Type) && written.As is StandsAs.Places or StandsAs.Temporary)
        {
            refused.Add(new RowRefusal(RowReason.Captured, receiver));
        }
        else if(receiver is not null && Operands.Unwrapped(receiver) is LocalReferenceExpression { Local: var task } && HoldsPendingTask(task, view))
        {
            refused.Add(new RowRefusal(RowReason.PendingTaskEscapes, receiver));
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

            refused.AddRange(Kept(local ? signature : signature with { Level = ThisTier.None }, node, view));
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

        if(byFunction && root is LocalVariable task && HoldsPendingTask(task, view))
        {
            return [new RowRefusal(RowReason.PendingTaskEscapes, at, root)];
        }

        return IsEnclosing(new Place(root), view) ? [new RowRefusal(RowReason.Captured, at, root)] : [];
    }

    private static bool IsEnclosing(Place place, BodyView view)
    {
        return place.Root is Installed || ReferenceEquals(place.Root, BodyView.ThisRoot) || (place.Root is LocalVariable local && view.IsOwnedValue(local.Type));
    }

    private static bool InPlace(Use use)
    {
        return use is { Role: UseRole.Receiver, Action: UseAction.Read or UseAction.Write };
    }

    private static bool HoldsPendingTask(LocalVariable local, BodyView view)
    {
        return BindsPendingTask(local, view)
            || (view.DeclarationOf(local) is LocalDeclarationStatement { Initializer: AsyncBlockExpression block }
                && Spawning(block, view).Any(made => made.Uses.Any(use => ReferenceEquals(use.Until, local))));
    }
}