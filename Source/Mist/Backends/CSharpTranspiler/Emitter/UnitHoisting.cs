using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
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
/// evaluated before the call is stored in a temporary ahead of it, so evaluation order survives. A local, a
/// literal, <c>this</c> and a lambda need no temporary, no call being able to change what they are. A value-type
/// receiver or a by-reference argument is read by C# as a location when the call is made, so what is stored
/// ahead of it is what the location is made of -- the object holding the field, the index -- and never the value
/// in it. A value-type receiver that is no location is a copy already, and is stored whole unless a call returned
/// it by reference.
/// <para>
/// A call under an operand that may not run -- the right side of a logical operator, a coalesce, a
/// conditional access's arguments, a <c>??=</c> value, a switch arm -- cannot move ahead of its statement, so
/// <see cref="ConditionalLowering"/> lowers the conditional holding it instead.
/// </para>
/// </summary>
internal static class UnitHoisting
{
    [ThreadStatic]
    private static Dictionary<Expression, Replacement>? substitutions;

    [ThreadStatic]
    private static Body? body;

    internal readonly record struct Replacement(string Text, bool IsLocation);

    public static Replacement? ReplacementOf(Expression expression)
    {
        return substitutions is not null && substitutions.TryGetValue(expression, out var replacement) ? replacement : null;
    }

    public static string? Substitution(Expression expression)
    {
        return ReplacementOf(expression)?.Text;
    }

    public static Body? Enter(Block block)
    {
        if(body is not null)
        {
            return null;
        }

        body = new Body(block);
        return body;
    }

    internal static bool CanResumePayload(Expression source, IEnumerable<Place> laterWrites)
    {
        if(LenderStorage.Of(source) is not { RequiresSelection: false, Place.Root: LocalVariable { IsRef: false } local } storage
            || laterWrites.Any(write => write == storage.Place || write.IsAncestorOf(storage.Place)))
        {
            return false;
        }

        return body?.CanChangeIndirectly(local) != true;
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

    internal static bool NeedsGuardStatements(SwitchExpression choice)
    {
        return choice.Arms.Any(arm => arm.Guard is { } guard && NeedsSequencing(guard));
    }

    private static bool NeedsSequencing(Expression expression)
    {
        var operands = Operands(expression);
        return expression is ResultPropagationExpression || (expression is SwitchExpression choice && BodyEmitter.SwitchOwns(choice))
            || LifetimeLowering.Active.EndsAtStatement(expression) || UnitCalls(expression).Any()
            || SuspensionIndex(operands) >= 0 || operands.Exists(operand => NeedsSequencing(operand.Expression));
    }

    private static int SuspensionIndex(List<Operand> operands)
    {
        if(!operands.Exists(operand => operand.Reading == Reading.Location))
        {
            return -1;
        }

        var lastAwait = operands.FindLastIndex(operand => BodyEmitter.ContainsAwait(operand.Expression));
        return lastAwait >= 0 && operands.Exists(NeedsPreparation) ? lastAwait : -1;
    }

    private static bool NeedsPreparation(Operand operand)
    {
        return operand.Reading == Reading.Location && Substitution(operand.Expression) is null
            && BodyEmitter.NeedsLocationPreparation(operand.Expression);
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
            InvocationExpression invocation => [.. Callee(invocation), .. Arguments(invocation.Arguments, invocation.Parameters, invocation.Receiver is MemberAccessExpression { IsConditional: true }, invocation.Method)],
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
            MemberAccessExpression { IsConditional: false } access
                when call.Method is { } method && ExtensionCalls.Carrier(method) is not null && StructReceivers.ByLocation(method)
                => [new Operand(access.Receiver, Reading: Reading.Location)],
            MemberAccessExpression access => [Receiver(access.Receiver)],
            _ => [new Operand(call.Receiver)],
        };
    }

    private static IEnumerable<Operand> Arguments(IReadOnlyList<Expression> arguments, IReadOnlyList<Parameter>? parameters, bool conditional, Method? method = null)
    {
        if(method?.SourceDeclaration is not null)
        {
            parameters = AsyncPromotion.Declaration(method).ParametersList;
        }

        return arguments.Select((argument, i) =>
        {
            var slot = parameters is null ? i : ValuePack.SlotOf(parameters, arguments.Count, i);
            var reading = ArgumentReading(parameters, slot, method);
            return reading == Reading.Location && !LendingConvention.LendsStorage(argument.Type)
                ? new Operand(argument, conditional, CaptureValue: true)
                : new Operand(argument, conditional, reading);
        });
    }

    private static Reading CastReading(CastOperator? conversion)
    {
        return CastLowering.ByLocation(conversion) ? Reading.Location : Reading.Value;
    }

    private static Reading ArgumentReading(IReadOnlyList<Parameter>? parameters, int index, Method? method = null)
    {
        if(parameters is null || index >= parameters.Count)
        {
            return Reading.Value;
        }

        var parameter = parameters[index];
        if(ArgumentKeywords.BorrowsByRef(parameter, method))
        {
            return Reading.Location;
        }

        return ArgumentKeywords.For(parameter, method).Length == 0 ? Reading.Value : Reading.Reference;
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

    private static bool IsInert(Expression expression)
    {
        return expression is LiteralExpression
            or VoidLiteralExpression
            or LocalReferenceExpression
            or ThisExpression
            or TypeReferenceExpression
            or TypeLiteralExpression
            or LambdaExpression
            or DefaultExpression
            or RegexLiteralExpression
            or FunctionReferenceExpression { Receiver: null };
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
            if(branchTaken && ReferenceEquals(expression, root))
            {
                operands = [.. operands.Select(operand => operand with { Conditional = false })];
            }

            var suspension = SuspensionIndex(operands);
            if(suspension >= 0 && reading == Reading.Value && !ReferenceEquals(expression, root)
                && expression is InvocationExpression callValue && !YieldsNothing(callValue) && !ContainsPropagation(expression))
            {
                // A nested call can follow effects that have no operand, such as construction before an initializer.
                Steps.Add(new Step(expression, StepKind.Defer));
                return false;
            }

            var hoisted = VisitAll(operands, suspension);

            if((expression is SwitchExpression choice && BodyEmitter.SwitchOwns(choice))
                || (expression is AssignmentExpression { IsCoalescing: true } assignment && TaggedOptional.VoidArm(assignment.Target.Type) is not null)
                || (!isValue && ReferenceEquals(expression, root) && expression is SwitchExpression or CoalesceExpression)
                || operands.Exists(operand => operand.Conditional && (NeedsSequencing(operand.Expression) || (suspension >= 0 && NeedsPreparation(operand)))))
            {
                return Lower(expression, operands, isValue, reading) || hoisted;
            }

            if(expression is ResultPropagationExpression)
            {
                Steps.Add(new Step(expression, StepKind.Propagate, isValue));
                return true;
            }

            if(!isValue || expression is not InvocationExpression call || !YieldsNothing(call))
            {
                return hoisted;
            }

            Steps.Add(new Step(expression, StepKind.Hoist));
            return true;
        }

        public bool VisitAll(List<Operand> operands)
        {
            return VisitAll(operands, SuspensionIndex(operands));
        }

        private bool VisitAll(List<Operand> operands, int suspension)
        {
            var starts = new int[operands.Count + 1];
            var last = -1;

            for(var i = 0; i < operands.Count; i++)
            {
                starts[i] = Steps.Count;
                var operand = operands[i];
                if(!operand.Conditional && VisitOperand(operands, i, suspension))
                {
                    last = i;
                }
            }

            starts[operands.Count] = Steps.Count;

            for(var i = last - 1; i >= 0; i--)
            {
                var operand = operands[i];
                var following = operands.Skip(i + 1);
                var acrossAwait = operand.Reading == Reading.Location && following.Any(next => BodyEmitter.ContainsAwait(next.Expression));
                var captureLocal = i < suspension || acrossAwait || following.Any(next => ContainsPropagation(next.Expression));
                Steps.InsertRange(starts[i + 1], Spills(operand, captureLocal, acrossAwait));
            }

            return last >= 0;
        }

        private bool VisitOperand(List<Operand> operands, int index, int suspension)
        {
            var operand = operands[index];
            var expression = operand.Expression;
            if(index <= suspension && NeedsPreparation(operand))
            {
                _ = spilled.Add(expression);
                var writes = operands.Skip(index + 1).SelectMany(next => Writes(next.Expression));
                Steps.Add(new Step(expression, StepKind.PrepareLocation, LaterWrites: writes));
                return true;
            }

            var hoisted = Visit(expression, isValue: true, operand.Reading);
            if(index != suspension || (hoisted && ReferenceEquals(Steps[^1].Expression, expression)))
            {
                return hoisted;
            }

            Steps.AddRange(Spills(operand, captureLocal: true, acrossAwait: operand.Reading == Reading.Location));
            return true;
        }

        private static IEnumerable<Place> Writes(Expression expression)
        {
            var targets = expression switch
            {
                AssignmentExpression assignment => Deconstructions.Pairs(assignment).Select(pair => pair.Target),
                CompoundAssignmentExpression compound => [compound.Target],
                InvocationExpression or NewExpression => BodyHolders.Handed(expression)
                    .Concat(SlotBorrowArguments.Of(expression).Select(site => site.Argument)),
                _ => Exchanges.Written(expression),
            };

            var direct = targets.Select(target => LenderStorage.Of(target)).OfType<LenderStorage>();
            return direct.Select(storage => storage.Place).Concat(Operands(expression).SelectMany(operand => Writes(operand.Expression)));
        }

        private bool Lower(Expression expression, List<Operand> operands, bool isValue, Reading reading)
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
                    || (expression is AssignmentExpression { IsCoalescing: true } assignment && TaggedOptional.VoidArm(assignment.Target.Type) is not null)
                    || SuspensionIndex(operands) >= 0;
                foreach(var operand in operands.Where(operand => !operand.Conditional))
                {
                    Steps.AddRange(Spills(operand, captureLocal));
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
                && switchExpression.Arms.Any(arm => arm.Guard is { } guard && UnitCalls(guard).Any()))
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

            return bound.Count > 0 && References(body?.Block ?? (object?)root ?? expression, bound) > References(expression, bound);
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

        private IEnumerable<Step> Spills(Operand operand, bool captureLocal = false, bool acrossAwait = false)
        {
            var expression = operand.Expression;
            var capture = (captureLocal || operand.CaptureValue) && operand.Reading == Reading.Value && expression is LocalReferenceExpression;
            var stable = expression is ResultPropagationExpression || (IsInert(expression) && !capture);

            if(operand.Conditional || Substitution(expression) is not null || spilled.Contains(expression))
            {
                return [];
            }

            if(operand.Reading == Reading.Location)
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
                return [new Step(expression, StepKind.SpillLocation, ReadOnly: operand.Reading == Reading.ReadonlyLocation)];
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
        PrepareLocation,
        Defer,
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

    internal sealed record Step(Expression Expression, StepKind Kind, bool Valued = true, bool ReadOnly = false,
        IEnumerable<Place>? LaterWrites = null);

    internal sealed record Unplaced(InvocationExpression Call, string Reason);

    private sealed record Operand(Expression Expression, bool Conditional = false, Reading Reading = Reading.Value, bool CaptureValue = false);

    internal sealed class Body(Block block) : IDisposable
    {
        private HashSet<object>? exposed;

        public Block Block { get; } = block;

        public bool CanChangeIndirectly(LocalVariable local)
        {
            exposed ??= UnseenWrites.Of(Block).Concat(BodyWalker.DescendantsAndSelf(Block).OfType<LocalDeclarationStatement>()
                .Where(declaration => declaration.Local.IsRef && declaration.Initializer is not null)
                .Select(declaration => LenderStorage.Of(declaration.Initializer!)?.Place.Root).OfType<LocalVariable>())
                .ToHashSet(ReferenceEqualityComparer.Instance);
            return exposed.Contains(local);
        }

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
            return Steps is [.., { Kind: StepKind.Lower or StepKind.Propagate, Valued: false } last] && ReferenceEquals(last.Expression, root);
        }

        public void Bind(Expression expression, string text, bool isLocation = false)
        {
            substitutions ??= [];
            substitutions[expression] = new Replacement(text, isLocation);
            bound.Add(expression);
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