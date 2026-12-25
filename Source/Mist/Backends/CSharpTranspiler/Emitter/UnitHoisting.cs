using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// A call yielding nothing, written where its value is taken. C# has no value for such a call, so it runs as a
/// statement ahead of the one holding it and the unit instance stands in its place. Every operand C# would have
/// evaluated before the call is stored in a temporary ahead of it when needed to preserve evaluation order. A
/// receiver passed by value is stored before the arguments. A receiver or argument read by location keeps its storage.
/// <para>
/// A call under an operand that may not run -- the right side of a logical operator, a coalesce, a
/// conditional access's arguments, a <c>??=</c> value, a switch arm -- cannot move ahead of its statement, so
/// <see cref="ConditionalLowering"/> lowers the conditional holding it instead.
/// </para>
/// </summary>
internal static partial class UnitHoisting
{
    [ThreadStatic]
    private static Dictionary<Expression, Replacement>? substitutions;

    [ThreadStatic]
    private static Block? body;

    [ThreadStatic]
    private static bool? bodyAwaits;

    internal readonly record struct Replacement(string? StoredText, bool IsLocation, bool Entered, bool IsLoan, string? SelectedRelease,
        string? CompoundRead = null, string? Construction = null, Func<string>? Render = null, bool IsPosition = false, string? CarriedRoot = null,
        bool Suspends = false, bool Refused = false, string? Borrow = null)
    {
        public string Text => Render?.Invoke() ?? StoredText!;

        public string Value => IsLoan ? $"{Text}.Value" : Text;

        public string Location => IsLoan ? $"{Text}.ReadonlyNative" : Text;
    }

    public static Replacement? ReplacementOf(Expression expression)
    {
        return substitutions is not null && substitutions.TryGetValue(expression, out var replacement)
            && replacement is not { StoredText: null, Render: null } ? replacement : null;
    }

    public static string? Substitution(Expression expression)
    {
        return ReplacementOf(expression)?.Value;
    }

    internal static bool AwaitsInPlace(Expression value, IEnumerable<Step>? ahead = null)
    {
        var evaluated = (substitutions?.Keys ?? Enumerable.Empty<Expression>()).Where(expression => ReplacementOf(expression) is { Suspends: false })
            .Concat((ahead ?? []).Where(step => step.Kind != StepKind.Defer).Select(step => step.Expression));
        return BodyEmitter.ContainsAwait(value, evaluated.ToHashSet<Expression>(ReferenceEqualityComparer.Instance));
    }

    internal static string? EnteredArgument(Expression expression)
    {
        return ReplacementOf(expression) is { Entered: true } value ? value.Text : null;
    }

    internal static string? BorrowOf(Expression expression)
    {
        return ReplacementOf(expression)?.Borrow;
    }

    internal static bool HoldsPosition(IndexExpression index)
    {
        return ReplacementOf(index.Index) is { IsPosition: true };
    }

    internal static string? CompoundRead(Expression target)
    {
        return substitutions?.GetValueOrDefault(target).CompoundRead;
    }

    internal static string? CarriedRoot(Expression lender)
    {
        return substitutions?.GetValueOrDefault(lender).CarriedRoot;
    }

    public static Body? Enter(Block block)
    {
        if(body is not null)
        {
            return null;
        }

        body = block;
        bodyAwaits = null;
        return new Body();
    }

    internal static bool BodyAwaits()
    {
        return body is not null && (bodyAwaits ??= BodyEmitter.ContainsAwait(body));
    }

    internal static bool MayExposeLocation(LocalVariable local, IReadOnlyList<Expression> later)
    {
        return later.Any(mentions)
            || (body is not null && BodyWalker.DescendantsAndSelf(body).Any(node =>
                (node is LambdaExpression or LocalFunctionStatement or AsyncBlockExpression or AsyncExpression { IsLift: true }
                    or LocalDeclarationStatement { Local.IsRef: true }) && mentions(node)));

        bool mentions(object node)
        {
            return BodyWalker.DescendantsAndSelf(node).OfType<LocalReferenceExpression>()
                .Any(reference => ReferenceEquals(reference.Local, local));
        }
    }

    public static Hoisting Plan(Expression? root, bool discarded = false, bool branchTaken = false,
        bool location = false, bool readOnly = false, bool inlineClones = false)
    {
        var planner = new Planner(root, branchTaken);

        if(root is not null)
        {
            var reading = (location, readOnly) switch
            {
                (true, true) => Reading.ReadonlyLocation,
                (true, false) => Reading.Location,
                _ => Reading.Value,
            };
            _ = planner.Visit(root, isValue: !discarded, reading, inlineClones);
        }

        return new Hoisting(planner.Steps, planner.Unplaced, planner.ReachedLate);
    }

    public static Hoisting Plan(IReadOnlyList<Expression> arguments, IReadOnlyList<Parameter>? parameters, IReadOnlyList<EmptySpread>? emptySpreads = null)
    {
        var planner = new Planner(null, branchTaken: false);
        var operands = Arguments(arguments, parameters, conditional: false, emptySpreads: emptySpreads).ToList();
        _ = planner.VisitAll(operands, cloneBoundary: ArgumentCloneBoundary(operands, 0, operands.Count));
        return new Hoisting(planner.Steps, planner.Unplaced, planner.ReachedLate);
    }

    public static Hoisting PlanConditionalArguments(InvocationExpression present)
    {
        var planner = new Planner(null, branchTaken: false);
        var operands = CallArguments(present).ToList();
        _ = planner.VisitAll(operands, owner: present, suspensionIndex: operands.FindLastIndex(operand => BodyEmitter.ContainsAwait(operand.Expression)),
            captureAll: true);
        return new Hoisting(planner.Steps, planner.Unplaced, planner.ReachedLate);
    }

    private static bool YieldsNothing(InvocationExpression call)
    {
        return TaskResult.Dropped(call) is { } task
            ? TaskResult.Of(TaskResult.Unaliased(task is InvocationExpression { Method: { } started } ? started.ReturnType : OptionalUnion.InnerType(task.Type) ?? task.Type)) is { } awaited && OptionalUnion.IsVoid(awaited)
            : OptionalUnion.IsVoid(call.Method?.ReturnType ?? call.Type);
    }

    internal static bool GuardNeedsStatements(Expression guard, bool includeRelevantBindings = true)
    {
        return NeedsSequencing(guard, includeRelevantBindings: includeRelevantBindings);
    }

    internal static bool TryLiftGuard(Expression expression, Func<Expression, bool> lift)
    {
        if(!NeedsSequencing(expression) || lift(expression))
        {
            return true;
        }

        return (expression is not SwitchExpression choice || !BodyEmitter.SwitchOwns(choice))
            && Operands(expression).All(operand => TryLiftGuard(operand.Expression, lift));
    }

    private static bool NeedsSequencing(Expression expression, bool inlineClones = false, bool includeRelevantBindings = true, bool inlineSpreads = false)
    {
        var operands = Operands(expression);
        return expression is ResultPropagationExpression
            || (expression is SwitchExpression choice && (includeRelevantBindings ? BodyEmitter.SwitchOwns(choice) : BodyEmitter.SwitchNeedsHandoff(choice)))
            || (expression is InvocationExpression call && BodyEmitter.SequencesConditionalArguments(call))
            || LifetimeLowering.Active.EndsAtStatement(expression) || UnitCalls(expression, needsStatement: inlineSpreads).Any()
            || BodyEmitter.SavesHeldCompoundTarget(expression) || StoresPresentLate(expression) || AwaitsBeforeNamedPlace(expression)
            || SuspensionIndex(operands, expression) >= 0 || (!inlineClones && ArgumentCloneBoundary(expression, operands) >= 0)
            || (!inlineClones && (PlaceDeferral(operands, expression) >= 0 || DefersOnItsPath(expression, operands)))
            || operands.Exists(operand => NeedsSequencing(operand.Expression, inlineClones || operand.Initializer, includeRelevantBindings, inlineSpreads));
    }

    private static bool StoresPresentLate(Expression expression)
    {
        return expression is AssignmentExpression { IsCoalescing: true }
            && (BodyEmitter.ReplaysLentReceiver(expression) || LifetimeLowering.MarksStore(expression));
    }

    // C# reads a location passed by reference before a later argument, which it cannot hold across an await.
    private static bool SuspendsFlagChange(Expression expression)
    {
        return expression is CompoundAssignmentExpression { Value: FlagChangeExpression change } && BodyEmitter.ContainsAwait(change);
    }

    private static int SuspensionIndex(List<Operand> operands, Expression? operation = null)
    {
        if(operation is not null && (ReplaysPattern(operation, operands) || SuspendsFlagChange(operation)))
        {
            var awaited = operands.FindLastIndex(operand => !operand.Conditional && BodyEmitter.ContainsAwait(operand.Expression));
            if(awaited >= 0)
            {
                return awaited;
            }
        }

        if(!operands.Exists(operand => operand.Reading == Reading.Location || operand.WrapsLoan || ReplaysPatternLocation(operand)))
        {
            return -1;
        }

        var lastAwait = operands.FindLastIndex(operand => BodyEmitter.ContainsAwait(operand.Expression));
        for(var i = 0; i <= lastAwait; i++)
        {
            var acrossAwait = i < lastAwait;
            var operand = operands[i];
            if(NeedsPreparation(operand, acrossAwait)
                || (acrossAwait && (operand.WrapsLoan || ReplaysPatternLocation(operand)
                    || (operand.Reading == Reading.Location
                        && (operand.ResumableLocation is not null || BodyEmitter.CanReplayLocalLocation(operand.Expression))))))
            {
                return lastAwait;
            }
        }

        return -1;
    }

    private static bool NeedsPreparation(Operand operand, bool acrossAwait)
    {
        return operand.Reading == Reading.Location && Substitution(operand.Expression) is null
            && !(acrossAwait && ReplaysPatternLocation(operand))
            && BodyEmitter.NeedsLocationPreparation(operand.Expression, acrossAwait);
    }

    private static bool ReplaysPatternLocation(Operand operand)
    {
        return (IsLocationReading(operand.Reading) || operand.Reading is Reading.Receiver or Reading.Reference)
            && BodyEmitter.ReplaysHeldPatternLocation(operand.Expression);
    }

    private static IEnumerable<Expression> UnitCalls(Expression expression, bool needsStatement = false)
    {
        if(Substitution(expression) is not null)
        {
            yield break;
        }

        if(expression is InvocationExpression call && YieldsNothing(call))
        {
            yield return call;
        }

        var inline = needsStatement && RunsInline(expression);
        foreach(var operand in Operands(expression))
        {
            if(!inline && RunsAhead(operand))
            {
                yield return operand.Expression;
            }

            foreach(var nested in UnitCalls(operand.Expression, needsStatement))
            {
                yield return nested;
            }
        }
    }

    internal static bool IsStable(Expression expression)
    {
        return expression is LiteralExpression
            or VoidLiteralExpression
            or LocalReferenceExpression
            or ThisExpression
            or TypeReferenceExpression
            or TypeLiteralExpression
            or LambdaExpression
            or DefaultExpression { Captures.Count: 0 }
            or RegexLiteralExpression
            or SpreadSourceReadExpression
            or FunctionReferenceExpression { Receiver: null, Captures.Count: 0 }
            || ConstantConversion.IntegerConstant(expression) is not null;
    }

    private static bool IsLocation(Expression expression)
    {
        return expression is MemberAccessExpression { Member: FieldResult } or IndexExpression;
    }

    private static bool ReadsElementValue(Operand operand)
    {
        return operand is { Reading: Reading.Receiver, Expression: IndexExpression index }
            && !Indexability.IsRange(index.Index.Type) && StorageLocations.NotALocation(index) is not null;
    }

    private static bool IsLocationReading(Reading reading)
    {
        return reading is Reading.Location or Reading.ExplicitLocation or Reading.ReadonlyLocation;
    }

    private static int FirstArgument(List<Operand> operands)
    {
        var first = operands.FindIndex(operand => operand.Argument >= 0 || operand.FillsNoSlot);
        return first < 0 ? operands.Count : first;
    }

    private sealed partial class Planner(Expression? root, bool branchTaken, Dictionary<Expression, bool>? suspendingReceivers = null)
    {
        private readonly HashSet<Expression> spilled = new(ReferenceEqualityComparer.Instance);

        public List<Step> Steps { get; } = [];

        public List<Unplaced> Unplaced { get; } = [];

        public bool Visit(Expression expression, bool isValue, Reading reading, bool inlineClones = false, bool spillAwait = false)
        {
            if(Substitution(expression) is not null)
            {
                return false;
            }

            if(IsLocationReading(reading) && expression is CloneExpression clone && CloneDemand.IsSkipped(clone))
            {
                return Visit(clone.Source, isValue, reading, inlineClones, spillAwait);
            }

            if(IsLocationReading(reading) && BodyEmitter.SameValueConversion(expression) is { } converted)
            {
                return Visit(converted, isValue, reading, inlineClones, spillAwait);
            }

            if(BodyEmitter.SavesHeldCompoundTarget(expression))
            {
                Steps.Add(new Step(expression, StepKind.HeldCompoundUpdate, isValue));
                return true;
            }

            if(KeepsSpreadsInline(expression))
            {
                return false;
            }

            if(expression is NewExpression creation && creation.Initializer.Any(entry => HasSuspendingConditionalCall(entry.Value))
                && BodyEmitter.CanSequenceInitializer(creation))
            {
                _ = VisitAll([.. Arguments(creation.Arguments, creation.Constructor?.ParametersList, conditional: false, creation.Constructor,
                    emptySpreads: creation.EmptySpreads)]);
                Steps.Add(new Step(creation, StepKind.Initialize));
                return true;
            }

            var operands = Operands(expression, reading);
            var taken = branchTaken && ReferenceEquals(expression, root);
            if(taken)
            {
                operands = [.. operands.Select(operand => operand with { Conditional = false })];
            }

            var sequencesConditionalArguments = !taken && expression is InvocationExpression conditional && BodyEmitter.SequencesConditionalArguments(conditional);
            var suspension = SuspensionIndex(operands, expression);
            var replaysPattern = suspension >= 0 && ReplaysPattern(expression, operands);
            if(!sequencesConditionalArguments && suspension >= 0 && reading == Reading.Value && !ReferenceEquals(expression, root) && !ContainsPropagation(expression)
                && operands is not [{ HoldsReceiver: true }, ..] && !(replaysPattern && CanInlinePatternReplay(expression, root))
                && (expression is InvocationExpression callValue ? !YieldsNothing(callValue) : replaysPattern))
            {
                // A nested call can follow effects that have no operand, such as construction before an initializer.
                Steps.Add(new Step(expression, StepKind.Defer));
                return false;
            }

            var late = spillAwait ? null : LocationAfterHeldAwait(expression, operands);
            if(late is not null && expression is InvocationExpression extended && BodyEmitter.CopiesExtensionReceiver(extended))
            {
                operands[0] = operands[0] with { Reading = Reading.Value };
                late = LocationAfterHeldAwait(expression, operands);
            }

            if(late is not null)
            {
                ReachedLate.Add(late);
            }

            var slotCall = expression is InvocationExpression invocation && BodyEmitter.SlotBindingPrefix(invocation) is { } prefix
                ? new SlotCall(invocation, prefix)
                : null;
            var conditionalSlotCall = slotCall is not null && !taken
                && expression is InvocationExpression { Receiver: MemberAccessExpression { IsConditional: true } };
            if(replaysPattern && expression is CompoundAssignmentExpression { Value: not FlagChangeExpression, Target: not IndexExpression } update)
            {
                Steps.Add(new Step(update.Target, StepKind.ReadCompoundTarget));
            }

            var cloneBoundary = inlineClones ? -1 : ArgumentCloneBoundary(expression, operands);
            var conditionalClones = cloneBoundary >= 0 && operands[cloneBoundary].Conditional;
            var lower = (expression is SwitchExpression choice && BodyEmitter.SwitchOwns(choice))
                || (expression is AssignmentExpression { IsCoalescing: true } assignment
                    && (TaggedOptional.VoidArm(assignment.Target.Type) is not null || BodyEmitter.TracksCoalescingTarget(assignment.Target) || StoresPresentLate(assignment)))
                || (!isValue && ReferenceEquals(expression, root) && expression is SwitchExpression or CoalesceExpression)
                || (expression is SwitchExpression or CoalesceExpression
                    && LifetimeLowering.Active.ReleaseOfSelection(expression) == SelectedRelease.Conditional)
                || conditionalSlotCall || conditionalClones
                || sequencesConditionalArguments
                || (!taken && !inlineClones && DefersOnItsPath(expression, operands))
                || operands.Exists(operand => operand.Conditional && (RunsAhead(operand) || NeedsSequencing(operand.Expression, inlineClones) || (suspension >= 0 && operand.Reading == Reading.Location)));
            if(lower && !taken && expression is InvocationExpression lending && BodyEmitter.LendsConditionalReceiver(lending))
            {
                // The conditional branch owns evaluation and capture of the receiver location.
                return Lower(expression, operands.FindAll(operand => operand.Conditional), isValue, reading, conditionalSlotCall: null, conditionalClones);
            }

            var hoisted = VisitAll(operands, expression, conditionalSlotCall ? null : slotCall, suspension,
                conditionalClones ? -1 : cloneBoundary, inlineClones, spillAwait);
            if(lower)
            {
                return Lower(expression, operands, isValue, reading, conditionalSlotCall ? slotCall : null, conditionalClones) || hoisted;
            }

            if(expression is ResultPropagationExpression)
            {
                Steps.Add(new Step(expression, StepKind.Propagate, isValue));
                return true;
            }

            if(slotCall is null && (expression is not InvocationExpression call || !YieldsNothing(call)
                || (!isValue && !BodyEmitter.BranchesForUnitCall(call))))
            {
                if(spillAwait && reading == Reading.Value
                    && (BodyEmitter.EvaluatedAwait(expression, awaitsConditionalTasks: false) is not null
                        || operands.Exists(operand => operand.Conditional && BodyEmitter.ContainsAwait(operand.Expression))))
                {
                    Steps.AddRange(Spills(new Operand(expression)));
                    return true;
                }

                return hoisted;
            }

            Steps.Add(new Step(expression, StepKind.Hoist, isValue));
            return true;
        }

        public bool VisitAll(List<Operand> operands, Expression? owner = null, SlotCall? slotCall = null,
            int? suspensionIndex = null, int cloneBoundary = -1, bool inlineClones = false, bool spillAwait = false, bool captureAll = false)
        {
            var suspension = suspensionIndex ?? SuspensionIndex(operands);
            var resumeAfter = cloneBoundary >= 0 && HasRefReturningReceiver(operands[0])
                ? operands.FindLastIndex(operand => BodyEmitter.ContainsAwait(operand.Expression))
                : -1;
            var deferral = inlineClones ? -1 : PlaceDeferral(operands, owner);
            var awaitsFirst = owner is not null && AwaitsBeforeNamedPlace(owner) ? operands.Count - 1 : -1;
            var starts = new int[operands.Count + 1];
            var last = -1;

            for(var i = 0; i < operands.Count; i++)
            {
                starts[i] = Steps.Count;
                var operand = operands[i];
                var initializer = operand.Initializer;
                if(!operand.Conditional && VisitOperand(operands, i, suspension, i <= cloneBoundary,
                    inlineClones || initializer, !initializer && (spillAwait || i == awaitsFirst || (i > 0 && i == resumeAfter)), i == deferral))
                {
                    last = i;
                }
            }

            if(last < 0 && cloneBoundary < 0 && !captureAll)
            {
                return false;
            }

            var firstValue = FirstValue(owner, operands);
            if(deferral >= 0 || last >= firstValue)
            {
                var ahead = TargetReadFirst(owner, findsPlaceAgain: deferral >= 0);
                Steps.InsertRange(starts[firstValue], ahead);
                for(var i = firstValue + 1; i < operands.Count; i++)
                {
                    starts[i] += ahead.Count;
                }
            }

            starts[operands.Count] = Steps.Count;

            var bindThrough = slotCall is null ? -1 : operands.FindLastIndex(operand => !operand.FillsNoSlot && operand.Argument <= slotCall.Prefix);
            var preservesValues = owner is TupleLiteralExpression
                || (last > 0 && owner is InvocationExpression call && BodyEmitter.HasDependentCallSlot(call));
            var copiesReceiver = cloneBoundary >= 0 && CopiesReadonlyRefReceiver(owner, operands[0].Expression);
            var lastInitializer = Steps.FindLastIndex(step => step.Kind == StepKind.Initialize);
            var spillThrough = captureAll ? operands.Count - 1 : Math.Max(cloneBoundary, Math.Max(last - 1, bindThrough));
            for(var i = spillThrough; i >= 0; i--)
            {
                if(i == 0 && resumeAfter > 0)
                {
                    continue;
                }

                var operand = operands[i];
                if(operand.FillsNoSlot)
                {
                    continue;
                }

                if(operand.Expression is SpreadExpression spread)
                {
                    operand = operand with { Expression = spread.Operand };
                }

                if(i < deferral && IsPlace(operand, owner))
                {
                    Steps.InsertRange(starts[i + 1], TestsReadWhereWritten(operand.Expression).SelectMany(test => Spills(new Operand(test), captureLocal: true)));
                    continue;
                }

                if(i > 0 && i < deferral && operand.Counted is not null && IsPlace(operands[i - 1], owner))
                {
                    operand = operand with { Counted = null };
                }

                var sequencesClones = i <= cloneBoundary;
                var following = operands.Skip(i + 1);
                var acrossAwait = (operand.Reading is Reading.Location or Reading.Receiver || ReplaysPatternLocation(operand))
                    && following.Any(next => BodyEmitter.ContainsAwait(next.Expression));
                var captureLocal = captureAll || starts[i + 1] <= lastInitializer || preservesValues || i < suspension || (spillAwait && i < last)
                    || acrossAwait || i < deferral || following.Any(next => ContainsPropagation(next.Expression))
                    || (i < last && MayChange(operand, following));
                var sequenced = starts[i] != starts[i + 1] && ReferenceEquals(Steps[starts[i + 1] - 1].Expression, operand.Expression);
                var alreadyEvaluated = sequenced && Steps[starts[i + 1] - 1].Kind != StepKind.Defer;
                var spillAt = starts[i + 1];
                if(i > 0 && i == resumeAfter)
                {
                    var receiver = copiesReceiver ? operands[0] with { Reading = Reading.Value } : operands[0];
                    spillAt = CaptureResumedReceiver(receiver, operand.Expression, starts[i], spillAt);
                }

                if((sequencesClones || spillAwait) && alreadyEvaluated)
                {
                    continue;
                }

                if(sequencesClones && ArgumentCloneSource(operand) is { } source)
                {
                    Steps.InsertRange(spillAt, SpillCloneSource(source));
                }
                else if(i == 0 && copiesReceiver)
                {
                    Steps.InsertRange(spillAt, Spills(new Operand(operand.Expression), captureLocal: true));
                }
                else if(slotCall is null || (acrossAwait && operand.ResumableLocation is null))
                {
                    Steps.InsertRange(spillAt, Spills(operand, captureLocal || sequencesClones, acrossAwait, scopedLocation: !sequencesClones));
                }
                else if(!sequenced && SpillSlotOperand(operand, slotCall.Invocation, operand.Argument, scopedLocation: !sequencesClones) is { } step)
                {
                    Steps.Insert(spillAt, step);
                }
            }

            return true;
        }

        private IEnumerable<Step> SpillCloneSource(Expression source)
        {
            return source switch
            {
                MemberAccessExpression { Member: FieldResult, Receiver: var receiver } => SpillCloneSource(receiver),
                FieldReferenceExpression or BackingFieldReferenceExpression => [],
                _ => Spills(new Operand(source)),
            };
        }

        private bool VisitOperand(List<Operand> operands, int index, int suspension, bool sequencingClones, bool inlineClones, bool spillAwait,
            bool deferral = false)
        {
            var operand = operands[index];
            var expression = operand.Expression;
            if(operand.FillsNoSlot)
            {
                return RunAhead(operand, inlineClones, spillAwait);
            }

            if(operand.Initializer && HasSuspendingConditionalCall(expression) && !ContainsPropagation(expression))
            {
                Steps.Add(new Step(expression, StepKind.Defer));
                return false;
            }

            if(operand.ResumesSelection)
            {
                _ = spilled.Add(expression);
                Steps.Add(new Step(expression, StepKind.PrepareSelectedLocation));
                return true;
            }

            if(index < suspension && operand.CarrierSelection is { } carrier)
            {
                _ = spilled.Add(expression);
                Steps.Add(new Step(expression, StepKind.PrepareCarrierLoan, Argument: carrier));
                return true;
            }

            if(index <= suspension && operand.ResumableLocation is null && NeedsPreparation(operand, index < suspension))
            {
                _ = spilled.Add(expression);
                var kind = index < suspension && BodyEmitter.NeedsResumableSelection(expression)
                    ? StepKind.PrepareSelectedLocation
                    : StepKind.PrepareLocation;
                Steps.Add(new Step(expression, kind, LaterOperands: [.. operands.Skip(index + 1).Select(value => value.Expression)]));
                return true;
            }

            var hoisted = Visit(expression, isValue: true, operand.Reading, inlineClones, spillAwait);
            if(hoisted && Steps[^1] is { Kind: StepKind.LowerLocation } lowered && ReferenceEquals(lowered.Expression, BodyEmitter.LocationOperand(expression)))
            {
                if(operand.Loan is { } loan && BodyEmitter.SelectsOtherTypes(expression, lowered.Expression.Type))
                {
                    _ = spilled.Add(expression);
                    Steps[^1] = lowered with { Argument = loan };
                }
                else if(BodyEmitter.SelectedOptionalPayload(expression) is not null)
                {
                    _ = spilled.Add(expression);
                    Steps[^1] = lowered with { Argument = new ArgumentBinding(expression.Type, null, null) };
                }
            }

            if((index != suspension && !deferral) || (sequencingClones && ArgumentCloneSource(operand) is not null)
                || (hoisted && ReferenceEquals(Steps[^1].Expression, expression)))
            {
                return hoisted;
            }

            var before = Steps.Count;
            Steps.AddRange(Spills(operand, captureLocal: true, acrossAwait: index == suspension && operand.Reading == Reading.Location));
            return index == suspension || hoisted || Steps.Count > before;
        }

        private bool Lower(Expression expression, List<Operand> operands, bool isValue, Reading reading, SlotCall? conditionalSlotCall,
            bool conditionalClones)
        {
            if(Refusal(expression) is { } reason)
            {
                foreach(var operand in operands.Where(operand => operand.Conditional))
                {
                    Unplaced.AddRange(UnitCalls(operand.Expression, needsStatement: true).Select(call => new Unplaced(call, reason)));
                }

                return false;
            }

            if(expression is InvocationExpression or AssignmentExpression or CompoundAssignmentExpression)
            {
                var defers = DefersOnItsPath(expression, operands);
                var captureLocal = defers || conditionalClones
                    || expression is AssignmentExpression { IsCoalescing: false, Target: MemberAccessExpression { IsConditional: true } }
                    || (expression is AssignmentExpression { IsCoalescing: true } assignment
                        && (TaggedOptional.VoidArm(assignment.Target.Type) is not null
                            || (assignment.Target is not MemberAccessExpression { IsConditional: true }
                                && BodyEmitter.CoalescingSetter(assignment.Target) is not null)))
                    || SuspensionIndex(operands, expression) >= 0;
                foreach(var operand in operands.Where(operand => !operand.Conditional && !(defers && IsPlace(operand, expression))))
                {
                    if(conditionalSlotCall is null)
                    {
                        Steps.AddRange(Spills(operand, captureLocal));
                    }
                    else if(SpillSlotOperand(operand, conditionalSlotCall.Invocation, -1) is { } step)
                    {
                        Steps.Add(step);
                    }
                }
            }

            var kind = IsLocationReading(reading) && expression is SwitchExpression or CoalesceExpression
                ? StepKind.LowerLocation
                : StepKind.Lower;
            Steps.Add(new Step(expression, kind, isValue, ReadOnly: reading == Reading.ReadonlyLocation));
            return true;
        }

        private string? Refusal(Expression expression)
        {
            if(expression is SwitchExpression switchExpression && !BodyEmitter.SwitchOwns(switchExpression)
                && switchExpression.Arms.Any(arm => arm.Guard is { } guard && UnitCalls(guard, needsStatement: true).Any()))
            {
                return "in a switch arm's guard, which C# evaluates in a case label that holds no statement";
            }

            return OutlivesLowering(expression)
                ? "in a conditional binding a pattern variable that is read after it, where C# would not see the variable as assigned"
                : null
                ;
        }

        private bool OutlivesLowering(Expression expression)
        {
            var bound = BodyWalker.DescendantsAndSelf(expression)
                .OfType<Pattern>()
                .Select(pattern => pattern.Binding)
                .OfType<LocalVariable>()
                .ToHashSet();

            return bound.Count > 0 && References(body ?? (object?)root ?? expression, bound) > References(expression, bound);
        }

        private static int References(object scope, HashSet<LocalVariable> locals)
        {
            return BodyWalker.DescendantsAndSelf(scope)
                .OfType<LocalReferenceExpression>()
                .Count(reference => locals.Contains(reference.Local));
        }

        private static bool ContainsPropagation(Expression expression)
        {
            return expression is ResultPropagationExpression || Operands(expression).Any(operand => ContainsPropagation(operand.Expression));
        }

        private Step? SpillSlotOperand(Operand operand, InvocationExpression invocation, int index, bool scopedLocation = true)
        {
            var expression = operand.Expression;
            if(operand.Conditional || BodyEmitter.IsBoundCallOperand(expression) || !spilled.Add(expression))
            {
                return null;
            }

            var kind = index < 0
                ? BodyEmitter.StatementReceiverBinding(invocation, expression)
                : BodyEmitter.StatementSlotBinding(expression, operand.Reading is not Reading.Value,
                    invocation.Parameters is { } parameters && index < parameters.Count && parameters[index].Modifier.Direction == ByRefDirection.In);

            if(index >= 0 && kind is BodyEmitter.SlotBindingKind.Location or BodyEmitter.SlotBindingKind.ReadonlyLocation
                && BodyEmitter.ReplaysLocalCallLocation(expression, invocation.Arguments.Skip(index + 1)))
            {
                return null;
            }

            return kind switch
            {
                BodyEmitter.SlotBindingKind.Location or BodyEmitter.SlotBindingKind.ReadonlyLocation => new Step(expression, StepKind.SpillLocation,
                    ReadOnly: operand.Reading == Reading.ReadonlyLocation || kind == BodyEmitter.SlotBindingKind.ReadonlyLocation,
                    ResumableLocation: operand.ResumableLocation, ScopedLocation: scopedLocation),
                BodyEmitter.SlotBindingKind.Value => new Step(expression, StepKind.Spill,
                    Argument: SlotOperandArgument(invocation, index, expression), InferType: index < 0 && expression is LocalReferenceExpression),
                _ => null,
            };
        }

        private static ArgumentBinding? SlotOperandArgument(InvocationExpression call, int index, Expression expression)
        {
            if(index < 0 || expression is not (LambdaExpression or FunctionReferenceExpression or LiteralExpression
                or VoidLiteralExpression or DefaultExpression or ArrayLiteralExpression or TupleLiteralExpression))
            {
                return null;
            }

            var collected = BodyEmitter.Collected(call.Arguments, call.Parameters, call.ParameterTypes);
            var parameter = call.Parameters is { } parameters && index < parameters.Count ? parameters[index] : null;
            var target = collected is var (slot, element) && index >= slot ? element
                : call.ParameterTypes is { } types && index < types.Count ? types[index]
                : parameter?.Type;
            return target is null ? null : new ArgumentBinding(target, parameter, call.Method);
        }

        private IEnumerable<Step> Spills(Operand operand, bool captureLocal = false, bool acrossAwait = false, bool scopedLocation = true)
        {
            var expression = operand.Expression;
            var captureLocalRead = (captureLocal || operand.CaptureValue) && expression switch
            {
                LocalReferenceExpression local => operand.Reading == Reading.Value || (local.Local.IsRef && IsLocationReading(operand.Reading)),
                ThisExpression => operand.Reading == Reading.Value && Receiver(expression).Reading == Reading.Receiver,
                _ => false,
            };
            var stable = expression is ResultPropagationExpression
                || (IsStable(expression) && !captureLocalRead && !LifetimeLowering.Active.HoldsOperand(expression));

            if(operand.Conditional || Substitution(expression) is not null || spilled.Contains(expression)
                || (acrossAwait && (ReplaysPatternLocation(operand)
                    || (operand.Reading == Reading.Location && BodyEmitter.CanReplayLocalLocation(expression)))))
            {
                return [];
            }

            if(operand.Counted is { } counted)
            {
                _ = spilled.Add(expression);
                return [new Step(expression, StepKind.SpillPosition, Counted: counted)];
            }

            if(operand.Reading == Reading.Location && operand.ResumableLocation is null)
            {
                var source = BodyEmitter.LocationOperand(expression);
                if(BodyEmitter.SpillsAsTemporary(source, acrossAwait))
                {
                    return Spills(new Operand(source), captureLocal: true);
                }

                if(acrossAwait && LenderStorage.Of(source) is not null)
                {
                    return Spills(new Operand(source, Reading: Reading.Reference), captureLocal);
                }
            }

            if(stable)
            {
                return [];
            }

            if(IsLocationReading(operand.Reading))
            {
                _ = spilled.Add(expression);
                return [new Step(expression, StepKind.SpillLocation, ReadOnly: operand.Reading == Reading.ReadonlyLocation,
                    ResumableLocation: operand.ResumableLocation, ScopedLocation: scopedLocation)];
            }

            if(operand.Reading == Reading.Receiver && BodyEmitter.LocationResult(expression) is { } result)
            {
                if(acrossAwait)
                {
                    // An arbitrary ref return cannot be carried through suspension. Acquire it at dispatch.
                    return [];
                }

                _ = spilled.Add(expression);
                return [new Step(expression, StepKind.SpillLocation, ReadOnly: result.ReturnsReadonlyRef, ScopedLocation: false)];
            }

            if(operand.Reading is Reading.Receiver or Reading.Reference && IsLocation(expression) && !ReadsElementValue(operand))
            {
                return [.. Operands(expression).SelectMany(operand => Spills(operand, captureLocal, acrossAwait, scopedLocation))];
            }

            if(operand.Reading is Reading.Value || (operand.Reading is Reading.Receiver && expression is not FieldReferenceExpression))
            {
                _ = spilled.Add(expression);
                return [new Step(expression, StepKind.Spill)];
            }

            return [];
        }
    }

    internal enum StepKind
    {
        Spill,
        SpillPosition,
        ReadCompoundTarget,
        Propagate,
        Hoist,
        Lower,
        LowerLocation,
        SpillLocation,
        PrepareLocation,
        PrepareSelectedLocation,
        PrepareCarrierLoan,
        Defer,
        HeldCompoundUpdate,
        Initialize,
    }

    private enum Reading
    {
        Value,
        Receiver,
        Reference,
        Location,
        ExplicitLocation,
        ReadonlyLocation,
        Fixed,
    }

    internal sealed record Step(
        Expression Expression, StepKind Kind, bool Valued = true, bool ReadOnly = false,
        ArgumentBinding? Argument = null, Expression? ResumableLocation = null, bool InferType = false, bool ScopedLocation = true, IReadOnlyList<Expression>? LaterOperands = null,
        IndexExpression? Counted = null);

    internal sealed record ArgumentBinding(IMistType Type, Parameter? Parameter, Method? Method);

    internal sealed record Unplaced(Expression Call, string Reason);

    private sealed record SlotCall(InvocationExpression Invocation, int Prefix);

    private sealed record Operand(Expression Expression, bool Conditional = false, Reading Reading = Reading.Value,
        Expression? ResumableLocation = null, bool CaptureValue = false, ArgumentBinding? Loan = null, bool CopiesOnEntry = false,
        bool Initializer = false, ArgumentBinding? CarrierSelection = null, int Argument = -1, bool FillsNoSlot = false,
        IndexExpression? Counted = null, bool HoldsReceiver = false, bool ResumesSelection = false)
    {
        public bool WrapsLoan => Loan is not null;
    }

    internal sealed class Body : IDisposable
    {
        public void Dispose()
        {
            body = null;
            installed = null;
        }
    }

    internal sealed class Hoisting(IReadOnlyList<Step> steps, IReadOnlyList<Unplaced> unplaced, IReadOnlyList<LateLocation>? reachedLate = null) : IDisposable
    {
        private readonly List<(Expression Expression, Replacement? Previous)> bound = [];

        public IReadOnlyList<Step> Steps { get; } = steps;

        public IReadOnlyList<Unplaced> Unplaced { get; } = unplaced;

        public IReadOnlyList<LateLocation> ReachedLate { get; } = reachedLate ?? [];

        public bool IsEmpty => Steps.Count == 0 && Unplaced.Count == 0 && ReachedLate.Count == 0;

        public bool Consumes(Expression root)
        {
            return Steps is [.., { Kind: StepKind.Lower or StepKind.Propagate or StepKind.Hoist or StepKind.HeldCompoundUpdate, Valued: false } last]
                && ReferenceEquals(last.Expression, root);
        }

        public void Bind(Expression expression, string text, bool isLocation = false, bool entered = false, bool isLoan = false,
            string? selectedRelease = null, string? construction = null, bool suspends = false)
        {
            Bind(expression, new Replacement(text, isLocation || isLoan, entered, isLoan, selectedRelease, Construction: construction, Suspends: suspends));
        }

        public void BindBorrow(Expression expression, string loan)
        {
            Bind(expression, new Replacement($"{loan}.Value", false, false, false, null, Borrow: loan));
        }

        public void BindPosition(Expression index, string text)
        {
            Bind(index, new Replacement(text, true, false, false, null, IsPosition: true));
        }

        public void BindCompoundRead(Expression target, string text)
        {
            Bind(target, (substitutions?.GetValueOrDefault(target) ?? default) with { CompoundRead = text });
        }

        public void BindCarriedRoot(Expression lender, string name)
        {
            Bind(lender, (substitutions?.GetValueOrDefault(lender) ?? default) with { CarriedRoot = name });
        }

        public void BindRefused(Expression location)
        {
            Bind(location, (substitutions?.GetValueOrDefault(location) ?? default) with { Refused = true });
        }

        public void Bind(Expression expression, Func<string> render)
        {
            Bind(expression, new Replacement(null, false, false, false, null, Render: render));
        }

        private void Bind(Expression expression, Replacement replacement)
        {
            substitutions ??= [];
            bound.Add((expression, substitutions.TryGetValue(expression, out var previous) ? previous : null));
            substitutions[expression] = replacement;
        }

        public void Dispose()
        {
            for(var i = bound.Count - 1; i >= 0; i--)
            {
                var (expression, previous) = bound[i];
                if(previous is { } replacement)
                {
                    substitutions![expression] = replacement;
                }
                else
                {
                    _ = substitutions!.Remove(expression);
                }
            }

            bound.Clear();
        }
    }
}