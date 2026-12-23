using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class UnitHoisting
{
    private static List<Operand> Operands(Expression expression, Reading reading = Reading.Value)
    {
        return expression switch
        {
            InvocationExpression caught when ClrCatch.Is(caught.Method) => [.. ClrCatchArguments.Prepare(caught).Select(input => new Operand(input.Value))],
            InvocationExpression invocation => [.. Callee(invocation), .. CallArguments(invocation)],
            NewExpression creation => [.. Arguments(creation.Arguments, creation.Constructor?.ParametersList, conditional: false, creation.Constructor, emptySpreads: creation.EmptySpreads),
                .. creation.Initializer.Select(entry => new Operand(entry.Value, Initializer: true))],
            MemberAccessExpression { Member: PropertyResult } access => [MemberReceiver(access)],
            MemberAccessExpression access when IsLocationReading(reading) && BodyEmitter.HeldSelection(access) is not null => [new Operand(access.Receiver, Reading: reading)],
            MemberAccessExpression access => [Receiver(access.Receiver)],
            IndexExpression index when BodyEmitter.ReplaysPayload(index.Receiver, [index.Index]) => [new Operand(index.Receiver, Reading: Reading.Location), IndexArgument(index)],
            IndexExpression index when BodyEmitter.HoldsElementFieldAcrossAwait(index)
                => [new Operand(index.Receiver, Reading: Reading.Location, HoldsReceiver: true), IndexArgument(index)],
            IndexExpression index => [ElementReceiver(index), IndexArgument(index)],
            ExtensionPropertyAccessExpression located when ExtensionPropertyCalls.Getter(located) is { Method: { } method } getter && StructReceivers.ByLocation(method) => [.. Callee(getter)],
            ExtensionPropertyAccessExpression extension => [Receiver(extension.Receiver)],
            FunctionReferenceExpression { Receiver: { } bound } => [Receiver(bound)],
            BinaryExpression { OperatorKind: BinaryOperatorKind.LogicalAnd or BinaryOperatorKind.LogicalOr } chain => Links(chain),
            BinaryExpression binary => [.. Arguments([binary.Left, binary.Right], binary.Operator?.ParametersList, conditional: false, binary.Operator)],
            CoalesceExpression coalesce =>
                [new Operand(coalesce.Left, Reading: IsLocationReading(reading) ? reading : Reading.Value), new Operand(coalesce.Right, Conditional: true)],
            AssignmentExpression { Target: MemberAccessExpression { IsConditional: true } target } assignment =>
                [new Operand(target.Receiver), new Operand(assignment.Value, Conditional: true)],
            AssignmentExpression assignment => [.. Target(assignment.Target), new Operand(assignment.Value, Conditional: assignment.IsCoalescing)],
            CompoundAssignmentExpression { Value: FlagChangeExpression change } flags => [.. Target(flags.Target),
                .. new[] { change.Flags, change.On }.Where(value => !BodyEmitter.IsConstant(value)).Select(value => new Operand(value))],
            CompoundAssignmentExpression compound => [.. Target(compound.Target),
                new Operand(compound.Value, Reading: ArgumentReading(compound.Operator?.ParametersList, 1, compound.Operator))],
            ReplaceExpression replace => [new Operand(replace.Value), .. Target(replace.Slot)],
            SwapExpression swap => [.. Target(swap.Left), .. Target(swap.Right)],
            UnaryExpression unary => [new Operand(unary.Operand, Reading: ArgumentReading(unary.Operator?.ParametersList, 0, unary.Operator))],
            CastExpression cast => [new Operand(cast.Operand, Reading: CastReading(cast.Operator))],
            ImplicitConversionExpression conversion => [new Operand(conversion.Operand, Reading: CastReading(conversion.Operator))],
            ResultIdentityExpression identity => [new Operand(identity.Operand)],
            ResultConstructionExpression construction => [new Operand(construction.Payload)],
            ResultPropagationExpression propagation => [new Operand(propagation.Operand)],
            AsExpression asExpression => [new Operand(asExpression.Operand)],
            IsPatternExpression isPattern => [new Operand(isPattern.Scrutinee, ResumesSelection: BodyEmitter.ResumesSelectedOptional(isPattern.Scrutinee))],
            CloneExpression clone => [new Operand(clone.Source)],
            SpreadExpression spread => [new Operand(spread.Operand, Reading: Reading.Fixed)],
            SpreadSourceExpression source => [new Operand(source.Operand)],
            AsyncExpression { IsLift: false } suppression => [new Operand(suppression.Operand)],
            InterpolatedStringExpression interpolated => [.. interpolated.Parts.OfType<InterpolatedStringHole>().Select(hole => new Operand(hole.Expression))],
            TupleLiteralExpression tuple => [.. tuple.Elements.Select(element => new Operand(element))],
            ArrayLiteralExpression array => [.. array.Elements.Select(element => new Operand(element))],
            FlagsLiteralExpression flags => [.. flags.Elements.Select(element => new Operand(element))],
            FlagReadExpression read => [new Operand(read.Receiver), new Operand(read.Flags)],
            FlagChangeExpression change => [new Operand(change.Flags), new Operand(change.On)],
            AnonymousObjectExpression anonymous => [.. anonymous.Values.Select(value => new Operand(value))],
            ArrayCreationExpression creation => [new Operand(creation.Size)],
            StackallocExpression allocation => [new Operand(allocation.Size)],
            SwitchExpression switchExpression =>
                [new Operand(switchExpression.Scrutinee, Conditional: BodyEmitter.SwitchPreparesScrutinee(switchExpression),
                    ResumesSelection: BodyEmitter.ResumesSelectedOptional(switchExpression.Scrutinee)),
                    .. switchExpression.Arms.SelectMany(Arm)],
            RangeExpression range => [.. new[] { range.Start, range.End }.OfType<Expression>().Select(bound => new Operand(bound))],
            _ => [],
        };
    }

    internal static IEnumerable<(Expression Location, bool CanReplay)> LocationsBeforeAwait(Block block, bool includeResumableSelections = true)
    {
        foreach(var (node, statementValue) in BodyWalker.DescendantsAndSelf<Expression?>(block, null, SequencedPatternUse))
        {
            if(node is not Expression expression)
            {
                continue;
            }

            if(expression is AssignmentExpression assign && BodyEmitter.ContainsAwait(assign.Value))
            {
                yield return (assign.Target, !assign.IsCoalescing && CanReplayAt(assign, statementValue, PlainPatternField(assign.Target)));
            }
            else if(expression is CompoundAssignmentExpression compound && BodyEmitter.ContainsAwait(compound.Value))
            {
                yield return (compound.Target, ReplayableCompound(compound)
                    && CanReplayAt(compound, statementValue, PlainPatternField(compound.Target)));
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
                if(awaits && (IsLocationReading(operand.Reading) || operand.Reading is Reading.Receiver or Reading.Reference)
                    && (includeResumableSelections || operand.Reading != Reading.Location || !BodyEmitter.NeedsResumableSelection(operand.Expression)))
                {
                    yield return (operand.Expression, i == 0 && expression is InvocationExpression call
                        && CanReplayAt(call, statementValue, ReplayableReceiver(call, operands)));
                }

                awaits |= BodyEmitter.ContainsAwait(operand.Expression);
            }
        }
    }

    private static Expression? SequencedPatternUse(object node, Expression? statementValue)
    {
        return node switch
        {
            ExpressionStatement statement => statement.Expression,
            ReturnStatement { IsRef: false } statement => statement.Value,
            LocalDeclarationStatement statement => statement.Initializer,
            Statement or Pattern or SwitchArm or LambdaExpression or AsyncExpression { IsLift: true } => null,
            _ => statementValue,
        };
    }

    private static bool CanReplayAt(Expression operation, Expression? statementValue, LocalReferenceExpression? receiver)
    {
        return statementValue is not null && receiver is not null
            && (ReferenceEquals(operation, statementValue) || CanInlinePatternReplay(operation, statementValue)
                || CanDeferPatternReplay(operation, receiver));
    }

    private static bool CanInlinePatternReplay(Expression operation, Expression? root)
    {
        // A direct static call has no receiver or earlier argument to evaluate before this operand.
        return root is InvocationExpression { Method.Modifiers.IsStatic: true, Captures.Count: 0, ContextTypes.Count: 0 } call
            && call.Arguments.Count > 0 && ReferenceEquals(call.Arguments[0], operation)
            && call.Receiver is MethodReferenceExpression or MemberAccessExpression { IsConditional: false, Receiver: TypeReferenceExpression }
            && !BodyEmitter.HasDependentCallSlot(call);
    }

    private static bool CanDeferPatternReplay(Expression operation, LocalReferenceExpression receiver)
    {
        return !RefStructs.Is(TypeNameEmitter.Closed(operation.Type)) && !BodyWalker.DescendantsAndSelf(operation).Any(node => node switch
        {
            LocalReferenceExpression { Local: var local } when !ReferenceEquals(local, receiver.Local) =>
                RefStructs.Is(TypeNameEmitter.Closed(local.Type)) || local.IsRef
                    || (local.Parameter is { } parameter && LendingConvention.PassesLocation(parameter))
                    || StructLeases.Of(local, LocalTiers.Current, addressable: true, asynchronous: false) is StructLease.Location or StructLease.ReadonlyLocation,
            ThisExpression self => IsStructInstance(self.Type),
            FieldReferenceExpression field => !field.Field.Modifiers.IsStatic && IsStructInstance(field.Field.DeclaringType),
            PropertyReferenceExpression property => !property.Property.Modifiers.IsStatic && IsStructInstance(property.Property.DeclaringType),
            MethodReferenceExpression method => !method.Method.Modifiers.IsStatic && IsStructInstance(method.Method.DeclaringType),
            FunctionReferenceExpression { Receiver: null } method =>
                !method.Method.Modifiers.IsStatic && IsStructInstance(method.Method.DeclaringType),
            _ => false,
        });
    }

    private static bool IsStructInstance(IMistType? type)
    {
        return type is not null && TypeNameEmitter.IsValueKind(TypeNameEmitter.Closed(type));
    }

    private static LocalReferenceExpression? ReplayableReceiver(InvocationExpression call, List<Operand> operands)
    {
        return call.Receiver is MemberAccessExpression { IsConditional: false, Receiver: LocalReferenceExpression local } access
            && ((operands[0] is { Reading: Reading.Receiver, Expression: var receiver } && ReferenceEquals(receiver, local))
                || (operands[0] is { Reading: Reading.Value, Expression: var callee } && ReferenceEquals(callee, access) && CallsMemberValue(call, access)))
            && PassesOnlyValues(call, operands.Skip(1))
            && (call.Method is null || !AsyncStructReceiver.NeedsCell(QualifiedCall.Callee(call)))
                ? local : null;
    }

    internal static bool LendsOnlyOutside(InvocationExpression call, Func<Expression, bool> reachesReceiver)
    {
        return CallArguments(call).All(operand => operand.Reading == Reading.Value || !reachesReceiver(operand.Expression)) && TakesArgumentsFirst(call);
    }

    private static bool PassesOnlyValues(InvocationExpression call, IEnumerable<Operand> arguments)
    {
        return arguments.All(operand => operand.Reading == Reading.Value && !operand.CaptureValue) && TakesArgumentsFirst(call);
    }

    private static bool TakesArgumentsFirst(InvocationExpression call)
    {
        return call.Captures.Count == 0 && !BodyEmitter.ReturnsLocation(call)
            && call.Arguments.All(argument => argument is not SpreadExpression) && !BodyEmitter.HasDependentCallSlot(call);
    }

    private static bool CallsMemberValue(InvocationExpression call, MemberAccessExpression access)
    {
        return call.Method is null && (access.Type is IFunctionType || access.Member is FieldResult or PropertyResult);
    }

    private static LocalReferenceExpression? PlainPatternField(Expression target)
    {
        return target is MemberAccessExpression
        {
            IsConditional: false, Receiver: LocalReferenceExpression local,
            Member: FieldResult { Field.Modifiers.IsStatic: false },
        } ? local : null;
    }

    internal static bool ReplayableCompound(CompoundAssignmentExpression compound)
    {
        return !CarriedOperator.Applies(compound) && PlainPatternField(compound.Target) is not null;
    }

    private static bool ReplaysPattern(Expression operation, List<Operand> operands)
    {
        if(BodyEmitter.ReplaysLentReceiver(operation))
        {
            return true;
        }

        var receiver = operation switch
        {
            InvocationExpression { Receiver: MemberAccessExpression { Receiver: LocalReferenceExpression local } } call
                when LocalNames.ReplaysPattern(local.Local) => ReplayableReceiver(call, operands),
            AssignmentExpression { IsCoalescing: false } assign => PlainPatternField(assign.Target),
            CompoundAssignmentExpression compound when ReplayableCompound(compound) => PlainPatternField(compound.Target),
            _ => null,
        };
        return receiver is not null && LocalNames.ReplaysPattern(receiver.Local);
    }

    private static List<Operand> Links(BinaryExpression chain)
    {
        return [.. GuardChain.Links(chain, chain.OperatorKind).Select((link, i) => new Operand(link, Conditional: i > 0))];
    }

    private static IEnumerable<Operand> Callee(InvocationExpression call)
    {
        if(LocalReceiverLambdas.Callee(call) is not null)
        {
            return [];
        }

        return call.Receiver switch
        {
            MethodReferenceExpression => [],
            MemberAccessExpression { Receiver: TypeReferenceExpression } when call.Method is { Modifiers.IsStatic: true } => [],
            MemberAccessExpression { IsConditional: false } access
                when call.Method is { } method && ExtensionCalls.Carrier(method) is not null && StructReceivers.ByLocation(method)
                => BodyEmitter.ReadsSlotsFromOperands(call)
                    ? [new Operand(access.Receiver, Reading: Reading.ExplicitLocation,
                        ResumableLocation: BodyEmitter.ResumableCallLocation(access.Receiver, call.Arguments))]
                    : [new Operand(access.Receiver, Reading: Reading.Location)],
            MemberAccessExpression { IsConditional: false } access
                when BodyEmitter.RoutedReceiverLocation(call, access.Receiver) is var location && location != ByRefDirection.None
                    && BodyEmitter.ReadsSlotsFromOperands(call)
                => [new Operand(access.Receiver, Reading: location == ByRefDirection.In ? Reading.ReadonlyLocation : Reading.ExplicitLocation,
                    ResumableLocation: BodyEmitter.ResumableCallLocation(access.Receiver, call.Arguments))],
            MemberAccessExpression { IsConditional: false, Receiver: LocalReferenceExpression local } access
                when LocalNames.ReplaysPattern(local.Local) && CallsMemberValue(call, access) => [new Operand(access)],
            MemberAccessExpression access when BodyEmitter.CopiesExtensionReceiver(call) && BodyEmitter.HasDependentCallSlot(call)
                => [new Operand(access.Receiver)],
            MemberAccessExpression { IsConditional: false } access
                when call.Method is { } member && BodyEmitter.LendsReceiverBeforeAwait(member, access.Receiver, call.Arguments)
                    && (BodyEmitter.IsSuspendingPlainSelection(access.Receiver) || BodyEmitter.CanReplayLocalLocation(access.Receiver))
                => [new Operand(access.Receiver, Reading: Reading.Location)],
            MemberAccessExpression { IsConditional: false } access when BodyEmitter.HoldsReceiverAcrossAwait(access.Receiver, call.Arguments)
                => [new Operand(access.Receiver, Reading: Reading.Location, HoldsReceiver: true)],
            MemberAccessExpression access when BodyEmitter.ResumesCalledSelection(call)
                => [new Operand(access.Receiver, Reading: Reading.Location, HoldsReceiver: true, ResumesSelection: true)],
            MemberAccessExpression { IsConditional: false } access when BodyEmitter.ReplaysPayload(access.Receiver, call.Arguments) => [new Operand(access.Receiver, Reading: Reading.Location)],
            MemberAccessExpression access when BodyEmitter.LendsCalledReceiver(call) => [new Operand(access.Receiver, Reading: Reading.Location)],
            MemberAccessExpression access => [MemberReceiver(access)],
            _ => [new Operand(call.Receiver)],
        };
    }

    private static IEnumerable<Operand> Arguments(IReadOnlyList<Expression> arguments, IReadOnlyList<Parameter>? parameters,
        bool conditional, Method? method = null, IReadOnlyList<IMistType>? targets = null, IReadOnlyList<EmptySpread>? emptySpreads = null)
    {
        if(method?.SourceDeclaration is not null)
        {
            parameters = AsyncPromotion.Declaration(method).ParametersList;
        }

        var packed = parameters is null ? null : BodyEmitter.FlattenedTupleSlot(parameters);
        var filling = 0;
        return EmptySpread.InOrder(arguments, emptySpreads ?? []).Select(argument =>
        {
            if(emptySpreads?.Any(empty => ReferenceEquals(empty.Spread, argument)) == true)
            {
                return new Operand(((SpreadExpression)argument).Operand, conditional, FillsNoSlot: true);
            }

            var i = filling++;
            var slot = parameters is null ? i : ValuePack.SlotOf(parameters, arguments.Count, i);
            if(argument is SpreadExpression spread && slot != packed && BodyEmitter.TupleWidth(spread.Operand.Type) == 0)
            {
                return new Operand(spread.Operand, conditional, Argument: i, FillsNoSlot: true);
            }

            var reading = ArgumentReading(parameters, slot, method, argument);
            var parameter = parameters is not null && slot < parameters.Count ? parameters[slot] : null;
            var target = targets is not null && slot < targets.Count ? targets[slot] : parameter?.Type;
            var loan = parameter is not null && target is not null && BorrowedCarrier.PassesLoan(parameter, method, target)
                ? new ArgumentBinding(target, parameter, method) : null;
            var carrierSelection = loan is not null && parameter is not null && ArgumentKeywords.BorrowsByRef(parameter, method)
                && BodyEmitter.IsSuspendingCarrierSelection(argument, loan.Type)
                ? loan : null;
            var copiesOnEntry = reading == Reading.Value && loan is null && parameter is not null
                && !AsyncLentLocations.TakesCell(method, parameter)
                && BodyEmitter.ClonesLentArgument(argument, parameter);
            return reading == Reading.Location && !LendingConvention.LendsStorage(argument.Type)
                ? new Operand(argument, conditional, CaptureValue: true, Loan: loan, CarrierSelection: carrierSelection, Argument: i)
                : new Operand(argument, conditional, reading, Loan: loan, CopiesOnEntry: copiesOnEntry, CarrierSelection: carrierSelection, Argument: i);
        });
    }

    private static IEnumerable<Operand> CallArguments(InvocationExpression call)
    {
        var conditional = call.Receiver is MemberAccessExpression { IsConditional: true };
        var arguments = Arguments(call.Arguments, call.Parameters, conditional, call.Method, call.ParameterTypes, call.EmptySpreads);
        return arguments.Select(operand =>
        {
            var index = operand.Argument;
            if(!conditional && (operand.Reading == Reading.Reference || IsLocationReading(operand.Reading))
                && BodyEmitter.ResumableCallLocation(operand.Expression, call.Arguments.Skip(index + 1)) is { } location
                && (BodyEmitter.ReadsSlotsFromOperands(call) || (operand.Reading == Reading.Location
                    && BodyEmitter.CanCaptureBorrowedLocation(operand.Expression))))
            {
                var parameters = call.Method is { } method ? AsyncPromotion.Declaration(method).ParametersList : call.Parameters!;
                var direction = parameters[ValuePack.SlotOf(parameters, call.Arguments.Count, index)].Modifier.Direction;
                return operand with
                {
                    Reading = direction switch
                    {
                        ByRefDirection.In => Reading.ReadonlyLocation,
                        ByRefDirection.Ref or ByRefDirection.Out => Reading.ExplicitLocation,
                        _ => operand.Reading,
                    },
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

    private static Reading ArgumentReading(IReadOnlyList<Parameter>? parameters, int index, Method? method = null, Expression? argument = null)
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

        if(ArgumentKeywords.For(parameter, method).Length == 0)
        {
            return Reading.Value;
        }

        if(argument is not null && BodyEmitter.ReturnsLocation(argument))
        {
            return parameter.Modifier.Direction == ByRefDirection.In ? Reading.ReadonlyLocation : Reading.ExplicitLocation;
        }

        return Reading.Reference;
    }

    private static Operand IndexArgument(IndexExpression index)
    {
        return new Operand(index.Index, Reading: ArgumentReading(index.Indexer?.ParametersList, 0), Counted: BodyEmitter.CountOf(index) is null ? null : index);
    }

    private static IEnumerable<Operand> Target(Expression target)
    {
        return target switch
        {
            MemberAccessExpression access => [Receiver(access.Receiver)],
            IndexExpression index => [Receiver(index.Receiver), IndexArgument(index)],
            InvocationExpression call when AwaitsPastHeldReceiver(call) => [new Operand(call, Reading: Reading.Receiver)],
            _ => [],
        };
    }

    private static IEnumerable<Operand> Arm(SwitchArm arm)
    {
        return new[] { arm.Guard, arm.Result }.OfType<Expression>().Select(part => new Operand(part, Conditional: true));
    }

    private static Operand MemberReceiver(MemberAccessExpression access)
    {
        return (!access.IsConditional && (BodyEmitter.LendsHeldSelection(access.Receiver) || BodyEmitter.HeldSelection(access.Receiver) is not null))
                || BodyEmitter.LendsPropertyReceiver(access)
            ? new Operand(access.Receiver, Reading: Reading.Location)
            : Receiver(access.Receiver);
    }

    private static Operand ElementReceiver(IndexExpression index)
    {
        return BodyEmitter.ResumesElementSelection(index) ? new Operand(index.Receiver, Reading: Reading.Location, HoldsReceiver: true, ResumesSelection: true)
            : BodyEmitter.LendsElementReceiver(index) ? new Operand(index.Receiver, Reading: Reading.Location) : Receiver(index.Receiver);
    }

    private static Operand Receiver(Expression receiver)
    {
        return new Operand(receiver, Reading: TypeNameEmitter.IsValueKind(TypeNameEmitter.Closed(receiver.Type)) ? Reading.Receiver : Reading.Value);
    }
}