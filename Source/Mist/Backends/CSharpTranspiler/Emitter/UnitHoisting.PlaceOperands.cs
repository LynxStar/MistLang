using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// An operand that names the place of an Owned_Value is used when the operation that takes it runs, not where it
/// is written (ownership-v3 Requirement 21.7), while C# reads an operand where it is written. So a later operand
/// that can store another value in that place is computed into a temporary first, with every operand written
/// before it that is no such place, and the place stays in the operation to be read when it runs. Only a later
/// operand that reaches the place can change it: one that names the place's local, or any at all where the place
/// is reached through <c>this</c> or through a local a <c>with</c> scope installs, which a member can reach
/// without naming it.
/// <para>
/// A copyable struct held in a field is such a place only to a member that can change it: one that cannot only
/// reads it, so it stays where it is written, as any read of a Copyable_Value does. A <c>??</c> or a
/// <c>switch</c> that only chooses among places is each of them, and stays in the operation whole, so its test
/// runs again when the operation does; what its test reads that is no place is still read where written. The
/// value of a <c>??=</c> and the arguments of a <c>?.</c> call run on one path only, so they are judged on that
/// path, inside its branch, and the receiver a <c>?.</c> tested is no place there: the call runs on the value
/// the test saw.
/// </para>
/// </summary>
internal static partial class UnitHoisting
{
    private static readonly object ThisRoot = new();

    [ThreadStatic]
    private static HashSet<LocalVariable>? installed;

    private static int PlaceDeferral(List<Operand> operands, Expression? owner)
    {
        var first = 0;
        while(first < operands.Count && PlaceRoots(operands[first], owner).Length == 0)
        {
            first++;
        }

        for(var later = operands.Count - 1; later > first; later--)
        {
            var value = operands[later].Expression;
            if(operands[later].Conditional || operands[later].Initializer || !MayStore(value))
            {
                continue;
            }

            for(var earlier = first; earlier < later; earlier++)
            {
                foreach(var root in PlaceRoots(operands[earlier], owner))
                {
                    if(Reaches(value, root))
                    {
                        return later;
                    }
                }
            }
        }

        return -1;
    }

    internal static bool DefersOnItsPath(Expression expression)
    {
        return DefersOnItsPath(expression, Operands(expression));
    }

    private static bool DefersOnItsPath(Expression expression, List<Operand> operands)
    {
        var onePath = expression switch
        {
            InvocationExpression { Receiver: MemberAccessExpression { IsConditional: true } } => true,
            AssignmentExpression { IsCoalescing: true, Target: var target } => target is not MemberAccessExpression { IsConditional: true }
                && BodyEmitter.CoalescingSetter(target) is null && !BodyEmitter.TracksCoalescingTarget(target),
            _ => false,
        };

        return onePath && operands.Exists(operand => operand.Conditional)
            && PlaceDeferral([.. operands.Select(operand => operand with { Conditional = false })], expression) >= 0;
    }

    private static bool MayStore(Expression expression)
    {
        return Substitution(expression) is null
            && (expression is InvocationExpression or NewExpression or PropertyReferenceExpression or ExtensionPropertyAccessExpression
                or AssignmentExpression or CompoundAssignmentExpression or ReplaceExpression or SwapExpression
                or MemberAccessExpression { Member: PropertyResult { Property.Modifiers.IsIntrinsic: false } }
                or IndexExpression { Indexer.Modifiers.IsIntrinsic: false }
                or BinaryExpression { Operator.Modifiers.IsIntrinsic: false } or UnaryExpression { Operator.Modifiers.IsIntrinsic: false }
                or CastExpression { Operator.Modifiers.IsIntrinsic: false } or ImplicitConversionExpression { Operator.Modifiers.IsIntrinsic: false }
                || Operands(expression).Exists(operand => MayStore(operand.Expression)));
    }

    private static bool ReadsCompoundFirst(CompoundAssignmentExpression compound)
    {
        return compound.IncrementForm == IncrementForm.None
            && !OwnedTypes.IsOwnedValue(compound.Target.Type, CloneDemand.Clones ?? FlowGraphs.Shared.Clones)
            && (compound.Target is not LocalReferenceExpression || MayChange(new Operand(compound.Target), [new Operand(compound.Value)]));
    }

    private static bool IsPlace(Operand operand, Expression? owner)
    {
        return PlaceRoots(operand, owner).Length > 0;
    }

    private static object[] PlaceRoots(Operand operand, Expression? owner)
    {
        var expression = operand.Expression;
        if(operand.Conditional || operand.Initializer || Substitution(expression) is not null
            || (owner is InvocationExpression { Receiver: MemberAccessExpression { IsConditional: true, Receiver: var tested } }
                && ReferenceEquals(tested, expression)))
        {
            return [];
        }

        if(ProgramAnalysis.Operands.Unwrapped(expression) is not (SwitchExpression or CoalesceExpression))
        {
            return PlaceRoot(expression, operand.Reading, owner) is { } root ? [root] : [];
        }

        var roots = new List<object>();
        return operand.Reading == Reading.Value && OwnedTypes.IsOwnedValue(expression.Type, CloneDemand.Clones ?? FlowGraphs.Shared.Clones)
            && Chooses(expression, conditional: false, roots, []) && !BindsItsOwnTest(expression) && !NeedsSequencing(expression)
            && LifetimeLowering.Active.ReleaseOfSelection(expression) != SelectedRelease.Conditional
            ? [.. roots] : [];
    }

    private static bool BindsItsOwnTest(Expression selection)
    {
        var read = TestsReadWhereWritten(selection).OfType<LocalReferenceExpression>().Select(test => test.Local).ToHashSet();
        return read.Count > 0 && BodyWalker.DescendantsAndSelf(selection).OfType<Pattern>().Any(pattern => pattern.Binding is { } bound && read.Contains(bound));
    }

    private static List<Expression> TestsReadWhereWritten(Expression selection)
    {
        var tests = new List<Expression>();
        _ = Chooses(selection, conditional: false, [], tests);
        return tests;
    }

    private static bool Chooses(Expression expression, bool conditional, List<object> roots, List<Expression> tests)
    {
        switch(ProgramAnalysis.Operands.Unwrapped(expression))
        {
            case CoalesceExpression coalesce:
                return Chooses(coalesce.Left, conditional, roots, tests) && Chooses(coalesce.Right, conditional: true, roots, tests);

            case SwitchExpression choice:
                var tested = choice.Scrutinee;
                if(choice.Arms.Any(arm => arm.Guard is not null)
                    || OwnedTypes.IsOwnedValue(tested.Type, CloneDemand.Clones ?? FlowGraphs.Shared.Clones)
                    || (conditional && tested is not (LiteralExpression or LocalReferenceExpression)))
                {
                    return false;
                }

                tests.Add(tested);
                return choice.Arms.All(arm => Chooses(arm.Result, conditional: true, roots, tests));

            case var place:
                if(PlaceRoot(place, Reading.Value, owner: null) is not { } root)
                {
                    return false;
                }

                roots.Add(root);
                return true;
        }
    }

    private static bool KeepsReceiver(Expression? owner, Expression receiver)
    {
        return owner switch
        {
            InvocationExpression { Method: { } method } call
                => ReferenceEquals(ProgramAnalysis.Operands.ReceiverOf(call), receiver) && StructReceivers.KeepsReceiver(method),
            IndexExpression { Indexer: { } indexer } index => ReferenceEquals(index.Receiver, receiver) && StructReceivers.KeepsReceiver(indexer),
            _ => false,
        };
    }

    private static object? PlaceRoot(Expression expression, Reading reading, Expression? owner)
    {
        var clones = CloneDemand.Clones ?? FlowGraphs.Shared.Clones;
        var at = ProgramAnalysis.Operands.Unwrapped(expression);
        var owned = OwnedTypes.IsOwnedValue(at.Type, clones);
        if(!owned && (reading == Reading.Value || KeepsReceiver(owner, expression)))
        {
            return null;
        }

        var fields = 0;
        while(at is MemberAccessExpression { IsConditional: false, Member: FieldResult { Field.Modifiers.IsStatic: false }, Receiver: var receiver })
        {
            at = ProgramAnalysis.Operands.Unwrapped(receiver);
            owned |= OwnedTypes.IsOwnedValue(at.Type, clones);
            fields++;
        }

        return at switch
        {
            LocalReferenceExpression local when owned => local.Local,
            ThisExpression when owned && (fields > 0 || TypeNameEmitter.IsValueKind(TypeNameEmitter.Closed(at.Type))) => ThisRoot,
            FieldReferenceExpression { Field: { Modifiers.IsStatic: false, DeclaringType: { } holder } }
                when owned || OwnedTypes.IsOwnedValue(holder, clones) => ThisRoot,
            BackingFieldReferenceExpression { Property: { Modifiers.IsStatic: false, DeclaringType: { } holder } }
                when owned || OwnedTypes.IsOwnedValue(holder, clones) => ThisRoot,
            _ => null,
        };
    }

    private static bool Reaches(Expression later, object root)
    {
        return root is not LocalVariable local
            || BodyWalker.DescendantsAndSelf(later).Any(node => node is LocalReferenceExpression reference && ReferenceEquals(reference.Local, local))
            || IsInstalled(local);
    }

    private static bool IsInstalled(LocalVariable local)
    {
        if(body is null)
        {
            return false;
        }

        if(installed is null)
        {
            installed = new HashSet<LocalVariable>(ReferenceEqualityComparer.Instance);
            foreach(var scope in BodyWalker.DescendantsAndSelf(body).OfType<WithBlockStatement>())
            {
                installed.UnionWith(BodyWalker.DescendantsAndSelf(scope.Value).OfType<LocalReferenceExpression>().Select(reference => reference.Local));
                if(scope.Binding is { } binding)
                {
                    _ = installed.Add(binding);
                }
            }
        }

        return installed.Contains(local);
    }

    private static int FirstValue(Expression? owner, List<Operand> operands)
    {
        return owner is CompoundAssignmentExpression { Value: FlagChangeExpression change }
            ? operands.TakeWhile(operand => !ReferenceEquals(operand.Expression, change.Flags) && !ReferenceEquals(operand.Expression, change.On)).Count()
            : operands.Count - 1;
    }

    private sealed partial class Planner
    {
        private List<Step> TargetReadFirst(Expression? owner, bool findsPlaceAgain)
        {
            var (target, value) = owner switch
            {
                AssignmentExpression { IsCoalescing: false } assignment => (assignment.Target, assignment.Value),
                CompoundAssignmentExpression compound => (compound.Target, compound.Value),
                _ => (null, null),
            };
            if(target is null || value is null)
            {
                return [];
            }

            var steps = new List<Step>();
            if(!findsPlaceAgain && BodyEmitter.LocationResult(target) is { } location)
            {
                var awaits = BodyEmitter.ContainsAwait(value);
                if((awaits && !OnlyNamesPlace(target, value)) || Substitution(target) is not null || !spilled.Add(target))
                {
                    return [];
                }

                if(!awaits)
                {
                    steps.Add(new Step(target, StepKind.SpillLocation, ReadOnly: location.ReturnsReadonlyRef, ScopedLocation: false));
                }
            }

            if(owner is CompoundAssignmentExpression { Value: not FlagChangeExpression } update && ReadsCompoundFirst(update)
                && !Steps.Exists(step => step.Kind == StepKind.ReadCompoundTarget && ReferenceEquals(step.Expression, target)))
            {
                steps.Add(new Step(target, StepKind.ReadCompoundTarget));
            }

            return steps;
        }
    }
}