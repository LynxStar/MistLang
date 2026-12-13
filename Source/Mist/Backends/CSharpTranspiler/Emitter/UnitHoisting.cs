using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis;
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
internal static class UnitHoisting
{
    [ThreadStatic]
    private static Dictionary<Expression, Substituted>? substitutions;

    [ThreadStatic]
    private static Block? body;

    public static string? Substitution(Expression expression)
    {
        return substitutions?.GetValueOrDefault(expression).Text;
    }

    internal static string? EnteredArgument(Expression expression)
    {
        return substitutions?.GetValueOrDefault(expression) is { Entered: true } value ? value.Text : null;
    }

    public static Body? Enter(Block block)
    {
        if(body is not null)
        {
            return null;
        }

        body = block;
        return new Body();
    }

    public static Hoisting Plan(Expression? root, bool discarded = false, bool branchTaken = false, bool location = false, bool readOnly = false)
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
            _ = planner.Visit(root, isValue: !discarded, reading);
        }

        return new Hoisting(planner.Steps, planner.Unplaced);
    }

    public static Hoisting Plan(IReadOnlyList<Expression> arguments, IReadOnlyList<Parameter>? parameters)
    {
        var planner = new Planner(null, branchTaken: false);
        _ = planner.VisitAll([.. Arguments(arguments, parameters, conditional: false)]);
        return new Hoisting(planner.Steps, planner.Unplaced);
    }

    private static bool YieldsNothing(InvocationExpression call)
    {
        return TaskResult.Dropped(call) is { } task
            ? TaskResult.Of(task is InvocationExpression started ? started.Method?.ReturnType ?? task.Type : task.Type) is { } awaited && OptionalUnion.IsVoid(awaited)
            : OptionalUnion.IsVoid(call.Method?.ReturnType ?? call.Type);
    }

    private static bool TakesUnit(Expression expression)
    {
        return expression is ResultPropagationExpression || (expression is SwitchExpression choice && BodyEmitter.SwitchOwns(choice))
            || LifetimeLowering.Active.EndsAtStatement(expression) || UnitCalls(expression).Any() || Operands(expression).Any(operand => TakesUnit(operand.Expression));
    }

    private static IEnumerable<InvocationExpression> UnitCalls(Expression expression)
    {
        if(Substitution(expression) is not null)
        {
            yield break;
        }

        if(expression is InvocationExpression call && YieldsNothing(call))
        {
            yield return call;
        }

        foreach(var operand in Operands(expression))
        {
            foreach(var nested in UnitCalls(operand.Expression))
            {
                yield return nested;
            }
        }
    }

    private static List<Operand> Operands(Expression expression, Reading reading = Reading.Value)
    {
        return expression switch
        {
            InvocationExpression caught when ClrCatch.Is(caught.Method) => [.. ClrCatchArguments.Prepare(caught).Select(input => new Operand(input.Value))],
            InvocationExpression invocation => [.. Callee(invocation), .. CallArguments(invocation)],
            NewExpression creation => [.. Arguments(creation.Arguments, creation.Constructor?.ParametersList, conditional: false), .. creation.Initializer.Select(entry => new Operand(entry.Value))],
            MemberAccessExpression access => [Receiver(access.Receiver)],
            IndexExpression index => [Receiver(index.Receiver), IndexArgument(index)],
            ExtensionPropertyAccessExpression extension => [Receiver(extension.Receiver)],
            FunctionReferenceExpression { Receiver: { } bound } => [Receiver(bound)],
            BinaryExpression { OperatorKind: BinaryOperatorKind.LogicalAnd or BinaryOperatorKind.LogicalOr } chain => Links(chain),
            BinaryExpression binary => [.. Arguments([binary.Left, binary.Right], binary.Operator?.ParametersList, conditional: false)],
            CoalesceExpression coalesce =>
                [new Operand(coalesce.Left, Reading: IsLocationReading(reading) ? reading : Reading.Value), new Operand(coalesce.Right, Conditional: true)],
            AssignmentExpression { Target: MemberAccessExpression { IsConditional: true } target } assignment =>
                [new Operand(target.Receiver), new Operand(assignment.Value, Conditional: true)],
            AssignmentExpression assignment => [.. Target(assignment.Target), new Operand(assignment.Value, Conditional: assignment.IsCoalescing)],
            CompoundAssignmentExpression compound => [.. Target(compound.Target),
                new Operand(compound.Value, Reading: ArgumentReading(compound.Operator?.ParametersList, 1))],
            ReplaceExpression replace => [new Operand(replace.Value), .. Target(replace.Slot)],
            SwapExpression swap => [.. Target(swap.Left), .. Target(swap.Right)],
            UnaryExpression unary => [new Operand(unary.Operand, Reading: ArgumentReading(unary.Operator?.ParametersList, 0))],
            CastExpression cast => [new Operand(cast.Operand, Reading: CastReading(cast.Operator))],
            ImplicitConversionExpression conversion => [new Operand(conversion.Operand, Reading: CastReading(conversion.Operator))],
            ResultIdentityExpression identity => [new Operand(identity.Operand)],
            ResultConstructionExpression construction => [new Operand(construction.Payload)],
            ResultPropagationExpression propagation => [new Operand(propagation.Operand)],
            AsExpression asExpression => [new Operand(asExpression.Operand)],
            IsPatternExpression isPattern => [new Operand(isPattern.Scrutinee)],
            CloneExpression clone => [new Operand(clone.Source)],
            SpreadExpression spread => [new Operand(spread.Operand, Reading: Reading.Fixed)],
            AsyncExpression { IsLift: false } suppression => [new Operand(suppression.Operand)],
            InterpolatedStringExpression interpolated => [.. interpolated.Parts.OfType<InterpolatedStringHole>().Select(hole => new Operand(hole.Expression))],
            TupleLiteralExpression tuple => [.. tuple.Elements.Select(element => new Operand(element))],
            ArrayLiteralExpression array => [.. array.Elements.Select(element => new Operand(element))],
            AnonymousObjectExpression anonymous => [.. anonymous.Values.Select(value => new Operand(value))],
            ArrayCreationExpression creation => [new Operand(creation.Size)],
            StackallocExpression allocation => [new Operand(allocation.Size)],
            SwitchExpression switchExpression => [new Operand(switchExpression.Scrutinee), .. switchExpression.Arms.SelectMany(Arm)],
            RangeExpression range => [.. new[] { range.Start, range.End }.OfType<Expression>().Select(bound => new Operand(bound))],
            _ => [],
        };
    }

    internal static IEnumerable<Expression> LocationsBeforeAwait(Block block)
    {
        foreach(var expression in BodyWalker.DescendantsAndSelf(block).OfType<Expression>())
        {
            if(expression is AssignmentExpression assign && BodyEmitter.ContainsAwait(assign.Value))
            {
                yield return assign.Target;
            }
            else if(expression is CompoundAssignmentExpression compound && BodyEmitter.ContainsAwait(compound.Value))
            {
                yield return compound.Target;
            }

            if(expression is not (InvocationExpression or NewExpression or IndexExpression or BinaryExpression))
            {
                continue;
            }

            var operands = Operands(expression);
            var awaits = false;
            for(var i = operands.Count - 1; i >= 0; i--)
            {
                var operand = operands[i];
                if(awaits && operand.Reading is Reading.Receiver or Reading.Reference or Reading.Location or Reading.ReadonlyLocation)
                {
                    yield return operand.Expression;
                }

                awaits |= BodyEmitter.ContainsAwait(operand.Expression);
            }
        }
    }

    private static List<Operand> Links(BinaryExpression chain)
    {
        return [.. GuardChain.Links(chain, chain.OperatorKind).Select((link, i) => new Operand(link, Conditional: i > 0))];
    }

    private static IEnumerable<Operand> Callee(InvocationExpression call)
    {
        return call.Receiver switch
        {
            MethodReferenceExpression => [],
            MemberAccessExpression { Receiver: TypeReferenceExpression } when call.Method is { Modifiers.IsStatic: true } => [],
            MemberAccessExpression { IsConditional: false } access
                when call.Method is { } method && ExtensionCalls.Carrier(method) is not null && StructReceivers.ByLocation(method)
                => [new Operand(access.Receiver, Reading: Reading.Location, ResumableLocation: BodyEmitter.ReadsSlotsFromOperands(call)
                    ? BodyEmitter.ResumableCallLocation(access.Receiver, call.Arguments)
                    : null)],
            MemberAccessExpression { IsConditional: false } access
                when BodyEmitter.RoutedReceiverLocation(call, access.Receiver) is var location && location != ByRefDirection.None
                    && BodyEmitter.ReadsSlotsFromOperands(call)
                => [new Operand(access.Receiver, Reading: location == ByRefDirection.In ? Reading.ReadonlyLocation : Reading.Location,
                    ResumableLocation: BodyEmitter.ResumableCallLocation(access.Receiver, call.Arguments))],
            MemberAccessExpression access when BodyEmitter.CopiesExtensionReceiver(call) && BodyEmitter.HasDependentCallSlot(call)
                => [new Operand(access.Receiver)],
            MemberAccessExpression access => [Receiver(access.Receiver)],
            _ => [new Operand(call.Receiver)],
        };
    }

    private static IEnumerable<Operand> Arguments(IReadOnlyList<Expression> arguments, IReadOnlyList<Parameter>? parameters, bool conditional)
    {
        return arguments.Select((argument, i) => new Operand(argument, conditional, ArgumentReading(parameters, i, argument)));
    }

    private static IEnumerable<Operand> CallArguments(InvocationExpression call)
    {
        var conditional = call.Receiver is MemberAccessExpression { IsConditional: true };
        var arguments = Arguments(call.Arguments, call.Parameters, conditional);
        return arguments.Select((operand, index) =>
        {
            if(!conditional && operand.Reading is Reading.Reference or Reading.Location or Reading.ReadonlyLocation
                && BodyEmitter.ResumableCallLocation(operand.Expression, call.Arguments.Skip(index + 1)) is { } location
                && BodyEmitter.ReadsSlotsFromOperands(call))
            {
                var direction = call.Parameters![index].Modifier.Direction;
                return operand with
                {
                    Reading = direction == ByRefDirection.In ? Reading.ReadonlyLocation : Reading.Location,
                    ResumableLocation = location,
                };
            }

            return operand;
        });
    }

    private static Reading CastReading(CastOperator? conversion)
    {
        return CastLowering.ByLocation(conversion) ? Reading.Location : Reading.Value;
    }

    private static Reading ArgumentReading(IReadOnlyList<Parameter>? parameters, int index, Expression? argument = null)
    {
        if(parameters is null || index >= parameters.Count)
        {
            return Reading.Value;
        }

        var parameter = parameters[index];
        if(LendingConvention.ByLocation(parameter))
        {
            return Reading.Location;
        }

        if(ArgumentKeywords.For(parameter).Length == 0)
        {
            return Reading.Value;
        }

        if(argument is not null && BodyEmitter.ReturnsLocation(argument))
        {
            return parameter.Modifier.Direction == ByRefDirection.In ? Reading.ReadonlyLocation : Reading.Location;
        }

        return Reading.Reference;
    }

    private static Operand IndexArgument(IndexExpression index)
    {
        return new Operand(index.Index, Reading: ArgumentReading(index.Indexer?.ParametersList, 0));
    }

    private static IEnumerable<Operand> Target(Expression target)
    {
        return target switch
        {
            MemberAccessExpression access => [Receiver(access.Receiver)],
            IndexExpression index => [Receiver(index.Receiver), IndexArgument(index)],
            _ => [],
        };
    }

    private static IEnumerable<Operand> Arm(SwitchArm arm)
    {
        return new[] { arm.Guard, arm.Result }.OfType<Expression>().Select(part => new Operand(part, Conditional: true));
    }

    private static Operand Receiver(Expression receiver)
    {
        return new Operand(receiver, Reading: TypeNameEmitter.IsValueKind(TypeNameEmitter.Closed(receiver.Type)) ? Reading.Receiver : Reading.Value);
    }

    internal static bool IsStable(Expression expression)
    {
        return expression is LiteralExpression
            or VoidLiteralExpression
            or LocalReferenceExpression
            or ResultPropagationExpression
            or ThisExpression
            or TypeReferenceExpression
            or TypeLiteralExpression
            or LambdaExpression
            or DefaultExpression { Captures.Count: 0 }
            or RegexLiteralExpression
            or FunctionReferenceExpression { Receiver: null }
            || ConstantConversion.IntegerConstant(expression) is not null;
    }

    private static bool IsLocation(Expression expression)
    {
        return expression is MemberAccessExpression { Member: FieldResult } or IndexExpression;
    }

    private static bool IsCopy(Expression expression)
    {
        return expression is not (FieldReferenceExpression or InvocationExpression { Signature.Modifiers.IsRef: true });
    }

    private static bool IsLocationReading(Reading reading)
    {
        return reading is Reading.Location or Reading.ReadonlyLocation;
    }

    private sealed class Planner(Expression? root, bool branchTaken)
    {
        private readonly HashSet<Expression> spilled = new(ReferenceEqualityComparer.Instance);

        public List<Step> Steps { get; } = [];

        public List<Unplaced> Unplaced { get; } = [];

        public bool Visit(Expression expression, bool isValue, Reading reading)
        {
            if(Substitution(expression) is not null)
            {
                return false;
            }

            if(IsLocationReading(reading) && expression is CloneExpression clone && CloneDemand.IsSkipped(clone))
            {
                return Visit(clone.Source, isValue, reading);
            }

            if(IsLocationReading(reading) && BodyEmitter.SameValueConversion(expression) is { } converted)
            {
                return Visit(converted, isValue, reading);
            }

            var operands = Operands(expression, reading);
            var taken = branchTaken && ReferenceEquals(expression, root);
            if(taken)
            {
                operands = [.. operands.Select(operand => operand with { Conditional = false })];
            }

            var slotCall = expression is InvocationExpression invocation && BodyEmitter.SlotBindingPrefix(invocation) is { } prefix
                ? new SlotCall(invocation, prefix)
                : null;
            var conditionalSlotCall = slotCall is not null && !taken
                && expression is InvocationExpression { Receiver: MemberAccessExpression { IsConditional: true } };
            var hoisted = VisitAll(operands, expression, conditionalSlotCall ? null : slotCall);

            if((expression is SwitchExpression choice && BodyEmitter.SwitchOwns(choice))
                || (expression is AssignmentExpression { IsCoalescing: true } assignment && TaggedOptional.VoidArm(assignment.Target.Type) is not null)
                || (!isValue && ReferenceEquals(expression, root) && expression is SwitchExpression or CoalesceExpression)
                || conditionalSlotCall
                || operands.Exists(operand => operand.Conditional && TakesUnit(operand.Expression)))
            {
                return Lower(expression, operands, isValue, reading, conditionalSlotCall ? slotCall : null) || hoisted;
            }

            if(expression is ResultPropagationExpression)
            {
                Steps.Add(new Step(expression, StepKind.Propagate, isValue));
                return true;
            }

            if(slotCall is null && (expression is not InvocationExpression call || !YieldsNothing(call)
                || (!isValue && !BodyEmitter.BranchesForUnitCall(call))))
            {
                return hoisted;
            }

            Steps.Add(new Step(expression, StepKind.Hoist, isValue));
            return true;
        }

        public bool VisitAll(List<Operand> operands, Expression? owner = null, SlotCall? slotCall = null)
        {
            var starts = new int[operands.Count + 1];
            var last = -1;

            for(var i = 0; i < operands.Count; i++)
            {
                starts[i] = Steps.Count;

                if(!operands[i].Conditional && Visit(operands[i].Expression, isValue: true, operands[i].Reading))
                {
                    last = i;
                }
            }

            if(last < 0)
            {
                return false;
            }

            starts[operands.Count] = Steps.Count;

            var firstArgument = operands.Count - (slotCall?.Invocation.Arguments.Count ?? 0);
            var bindThrough = slotCall is null ? -1 : firstArgument + slotCall.Prefix;
            var preservesValues = owner is TupleLiteralExpression
                || (last > 0 && owner is InvocationExpression call && BodyEmitter.HasDependentCallSlot(call));
            for(var i = Math.Max(last - 1, bindThrough); i >= 0; i--)
            {
                var operand = operands[i];
                if(slotCall is null)
                {
                    var preserveRead = preservesValues || operands.Skip(i + 1).Any(next => ContainsPropagation(next.Expression));
                    Steps.InsertRange(starts[i + 1], Spills(operand, captureLocal: preserveRead));
                }
                else if((starts[i] == starts[i + 1] || !ReferenceEquals(Steps[starts[i + 1] - 1].Expression, operand.Expression))
                    && SpillSlotOperand(operand, slotCall.Invocation, i - firstArgument) is { } step)
                {
                    Steps.Insert(starts[i + 1], step);
                }
            }

            return true;
        }

        private bool Lower(Expression expression, List<Operand> operands, bool isValue, Reading reading, SlotCall? conditionalSlotCall)
        {
            if(Refusal(expression) is { } reason)
            {
                foreach(var operand in operands.Where(operand => operand.Conditional))
                {
                    Unplaced.AddRange(UnitCalls(operand.Expression).Select(call => new Unplaced(call, reason)));
                }

                return false;
            }

            if(expression is InvocationExpression or AssignmentExpression or CompoundAssignmentExpression)
            {
                var captureLocal = expression is AssignmentExpression { IsCoalescing: false, Target: MemberAccessExpression { IsConditional: true } }
                    || (expression is AssignmentExpression { IsCoalescing: true } assignment && TaggedOptional.VoidArm(assignment.Target.Type) is not null);
                foreach(var operand in operands.Where(operand => !operand.Conditional))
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
                && switchExpression.Arms.Any(arm => arm.Guard is { } guard && TakesUnit(guard)))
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

        private Step? SpillSlotOperand(Operand operand, InvocationExpression invocation, int index)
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

            return kind switch
            {
                BodyEmitter.SlotBindingKind.Location or BodyEmitter.SlotBindingKind.ReadonlyLocation => new Step(expression, StepKind.SpillLocation,
                    ReadOnly: operand.Reading == Reading.ReadonlyLocation || kind == BodyEmitter.SlotBindingKind.ReadonlyLocation,
                    ResumableLocation: operand.ResumableLocation),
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

        private IEnumerable<Step> Spills(Operand operand, bool captureLocal = false)
        {
            var expression = operand.Expression;
            var captureLocalRead = captureLocal && expression switch
            {
                LocalReferenceExpression local => operand.Reading == Reading.Value || (local.Local.IsRef && IsLocationReading(operand.Reading)),
                ThisExpression => operand.Reading == Reading.Value && Receiver(expression).Reading == Reading.Receiver,
                _ => false,
            };
            var stable = IsStable(expression) && !captureLocalRead;

            if(operand.Conditional || stable || Substitution(expression) is not null || spilled.Contains(expression))
            {
                return [];
            }

            if(IsLocationReading(operand.Reading))
            {
                _ = spilled.Add(expression);
                return [new Step(expression, StepKind.SpillLocation, ReadOnly: operand.Reading == Reading.ReadonlyLocation, ResumableLocation: operand.ResumableLocation)];
            }

            if(operand.Reading is Reading.Receiver or Reading.Reference && IsLocation(expression))
            {
                return [.. Operands(expression).SelectMany(operand => Spills(operand, captureLocal))];
            }

            if(operand.Reading is Reading.Value || (operand.Reading is Reading.Receiver && IsCopy(expression)))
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
        Propagate,
        Hoist,
        Lower,
        LowerLocation,
        SpillLocation,
    }

    private enum Reading
    {
        Value,
        Receiver,
        Reference,
        Location,
        ReadonlyLocation,
        Fixed,
    }

    internal sealed record Step(
        Expression Expression, StepKind Kind, bool Valued = true, bool ReadOnly = false,
        ArgumentBinding? Argument = null, Expression? ResumableLocation = null, bool InferType = false);

    internal sealed record ArgumentBinding(IMistType Type, Parameter? Parameter, Method? Method);

    internal sealed record Unplaced(InvocationExpression Call, string Reason);

    private readonly record struct Substituted(string Text, bool Entered);

    private sealed record SlotCall(InvocationExpression Invocation, int Prefix);

    private sealed record Operand(Expression Expression, bool Conditional = false, Reading Reading = Reading.Value, Expression? ResumableLocation = null);

    internal sealed class Body : IDisposable
    {
        public void Dispose()
        {
            body = null;
        }
    }

    internal sealed class Hoisting(IReadOnlyList<Step> steps, IReadOnlyList<Unplaced> unplaced) : IDisposable
    {
        private readonly List<Expression> bound = [];

        public IReadOnlyList<Step> Steps { get; } = steps;

        public IReadOnlyList<Unplaced> Unplaced { get; } = unplaced;

        public bool IsEmpty => Steps.Count == 0 && Unplaced.Count == 0;

        public bool Consumes(Expression root)
        {
            return Steps is [.., { Kind: StepKind.Lower or StepKind.Propagate or StepKind.Hoist, Valued: false } last] && ReferenceEquals(last.Expression, root);
        }

        public void Bind(Step step, string text)
        {
            substitutions ??= [];
            substitutions[step.Expression] = new Substituted(text, step.Argument is not null);
            bound.Add(step.Expression);
        }

        public void Dispose()
        {
            foreach(var expression in bound)
            {
                _ = substitutions?.Remove(expression);
            }
        }
    }
}