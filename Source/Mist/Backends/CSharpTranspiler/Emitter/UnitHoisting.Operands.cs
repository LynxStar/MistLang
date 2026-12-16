using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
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
            NewExpression creation => [.. Arguments(creation.Arguments, creation.Constructor?.ParametersList, conditional: false, creation.Constructor), .. creation.Initializer.Select(entry => new Operand(entry.Value))],
            MemberAccessExpression access => [Receiver(access.Receiver)],
            IndexExpression index => [Receiver(index.Receiver), IndexArgument(index)],
            ExtensionPropertyAccessExpression extension => [Receiver(extension.Receiver)],
            FunctionReferenceExpression { Receiver: { } bound } => [Receiver(bound)],
            BinaryExpression { OperatorKind: BinaryOperatorKind.LogicalAnd or BinaryOperatorKind.LogicalOr } chain => Links(chain),
            BinaryExpression binary => [.. Arguments([binary.Left, binary.Right], binary.Operator?.ParametersList, conditional: false, binary.Operator)],
            CoalesceExpression coalesce =>
                [new Operand(coalesce.Left, Reading: IsLocationReading(reading) ? reading : Reading.Value), new Operand(coalesce.Right, Conditional: true)],
            AssignmentExpression { Target: MemberAccessExpression { IsConditional: true } target } assignment =>
                [new Operand(target.Receiver), new Operand(assignment.Value, Conditional: true)],
            AssignmentExpression assignment => [.. Target(assignment.Target), new Operand(assignment.Value, Conditional: assignment.IsCoalescing)],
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
                if(awaits && (IsLocationReading(operand.Reading) || operand.Reading is Reading.Receiver or Reading.Reference))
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
            MemberAccessExpression access when BodyEmitter.CopiesExtensionReceiver(call) && BodyEmitter.HasDependentCallSlot(call)
                => [new Operand(access.Receiver)],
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
            var reading = ArgumentReading(parameters, slot, method, argument);
            var parameter = parameters is not null && slot < parameters.Count ? parameters[slot] : null;
            var wrapsLoan = parameter is not null && BorrowedCarrier.PassesLoan(parameter, method);
            var copiesOnEntry = reading == Reading.Value && !wrapsLoan && parameter is not null
                && !AsyncLentLocations.TakesCell(method, parameter)
                && BodyEmitter.LentArgumentCopy(argument, parameter) != BodyEmitter.LentCopyKind.None;
            return reading == Reading.Location && !LendingConvention.LendsStorage(argument.Type)
                ? new Operand(argument, conditional, CaptureValue: true, WrapsLoan: wrapsLoan)
                : new Operand(argument, conditional, reading, WrapsLoan: wrapsLoan, CopiesOnEntry: copiesOnEntry);
        });
    }

    private static IEnumerable<Operand> CallArguments(InvocationExpression call)
    {
        var conditional = call.Receiver is MemberAccessExpression { IsConditional: true };
        var arguments = Arguments(call.Arguments, call.Parameters, conditional, call.Method);
        return arguments.Select((operand, index) =>
        {
            if(!conditional && (operand.Reading == Reading.Reference || IsLocationReading(operand.Reading))
                && BodyEmitter.ResumableCallLocation(operand.Expression, call.Arguments.Skip(index + 1)) is { } location
                && BodyEmitter.ReadsSlotsFromOperands(call))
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
}