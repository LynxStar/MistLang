using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class UnitHoisting
{
    internal sealed record InlineArguments(Expression Anchor, IReadOnlyList<Step> Spills);

    internal static bool DelaysClone(Expression expression)
    {
        return ArgumentClone(expression) is not null;
    }

    internal static InlineArguments? PlanInlineArguments(
        IReadOnlyList<Expression> arguments, IReadOnlyList<Parameter>? parameters, Method? callee)
    {
        var operands = Arguments(arguments, parameters, conditional: false, callee).ToList();
        var end = ArgumentCloneBoundary(operands, 0, operands.Count);
        if(end < 0)
        {
            return null;
        }

        var start = operands.FindIndex(operand => ArgumentClone(operand.Expression) is not null);
        var planner = new Planner(null, branchTaken: false);
        return new InlineArguments(operands[start].Expression, planner.InlineSpills(operands, start, end));
    }

    private sealed partial class Planner
    {
        private int CaptureResumedReceiver(Operand receiver, Expression argument, int start, int end)
        {
            var evaluated = new HashSet<Expression>(ReferenceEqualityComparer.Instance);
            var resumedAt = end;
            for(var i = start; i < end; i++)
            {
                var step = Steps[i];
                if(step.Kind == StepKind.Defer)
                {
                    continue;
                }

                if(BodyEmitter.ContainsAwait(step.Expression, evaluated))
                {
                    resumedAt = i + 1;
                }

                _ = evaluated.Add(step.Expression);
            }

            // An await still inside the argument's spill must complete before the receiver's alias exists.
            var awaitsInSpill = BodyEmitter.ContainsAwait(argument, evaluated);
            var receiverSteps = Spills(receiver).ToList();
            Steps.InsertRange(awaitsInSpill ? end : resumedAt, receiverSteps);
            return awaitsInSpill ? end : end + receiverSteps.Count;
        }

        public IReadOnlyList<Step> InlineSpills(List<Operand> operands, int start, int end)
        {
            for(var i = start; i <= end; i++)
            {
                var operand = operands[i];
                if(ArgumentClone(operand.Expression) is { } clone)
                {
                    Steps.AddRange(SpillCloneSource(clone.Source));
                }
                else
                {
                    var value = operand.Expression is SpreadExpression spread ? operand with { Expression = spread.Operand } : operand;
                    Steps.AddRange(Spills(value, captureLocal: true));
                }
            }

            return Steps;
        }
    }

    private static int ArgumentCloneBoundary(Expression expression, List<Operand> operands)
    {
        return expression switch
        {
            InvocationExpression call when !ClrCatch.Is(call.Method)
                => ArgumentCloneBoundary(operands, operands.Count - call.Arguments.Count, operands.Count),
            NewExpression creation => ArgumentCloneBoundary(operands, 0, creation.Arguments.Count),
            _ => -1,
        };
    }

    private static int ArgumentCloneBoundary(List<Operand> operands, int first, int end)
    {
        var hasClone = false;
        for(var i = first; i < end; i++)
        {
            var expression = operands[i].Expression;
            if(hasClone && HasOperandEffect(expression))
            {
                return end - 1;
            }

            hasClone |= ArgumentClone(expression) is not null;
        }

        return -1;
    }

    private static CloneExpression? ArgumentClone(Expression expression)
    {
        return expression is CloneExpression clone && Substitution(clone) is null && !CloneDemand.IsSkipped(clone)
            && (clone.CopiesOwnedFields || clone.IsLifted || !IntrinsicCalls.ClonesAsItself(clone.Source.Type))
            ? clone
            : null;
    }

    private static bool CopiesReadonlyRefReceiver(Expression? owner, Expression operand)
    {
        if(owner is not InvocationExpression
            {
                Receiver: MemberAccessExpression { IsConditional: false, Receiver: var receiver },
                Method: { } method,
            } || !ReferenceEquals(operand, receiver))
        {
            return false;
        }

        method = method.SourceDeclaration ?? method;
        return method is { DeclaringType: StructType { IsReadonly: false } structure, Modifiers.IsStatic: false }
            && !AsyncStructReceiver.NeedsCell(method)
            && ReadsReadonlyRef(receiver)
            && !ReadonlyEmission.For(structure).OnMethod(method);
    }

    private static bool ReadsReadonlyRef(Expression receiver)
    {
        return receiver switch
        {
            LocalReferenceExpression { Local: { IsRef: true, IsReadonly: true } } => true,
            LocalReferenceExpression { Local.Parameter.Modifier.Direction: ByRefDirection.In } => true,
            MemberAccessExpression { Member: FieldResult { Field.Modifiers.IsStatic: false }, Receiver: var owner }
                when Receiver(owner).Reading == Reading.Receiver => ReadsReadonlyRef(owner),
            _ => BodyEmitter.LocationResult(receiver)?.ReturnsReadonlyRef == true,
        };
    }

    private static bool HasRefReturningReceiver(Operand operand)
    {
        return operand.Reading == Reading.Receiver
            && (BodyEmitter.ReturnsLocation(operand.Expression)
                || (operand.Expression is MemberAccessExpression { Member: FieldResult { Field.Modifiers.IsStatic: false }, Receiver: var owner }
                    && HasRefReturningReceiver(Receiver(owner))));
    }

    private static bool HasOperandEffect(Expression expression)
    {
        return Substitution(expression) is null
            && (expression is InvocationExpression or NewExpression or PropertyReferenceExpression or ExtensionPropertyAccessExpression
                or MemberAccessExpression { Member: PropertyResult } or IndexExpression { Indexer: not null }
                or BinaryExpression { Operator: not null } or UnaryExpression { Operator: not null }
                or CastExpression { Operator: not null } or ImplicitConversionExpression { Operator: not null }
                or AssignmentExpression or CompoundAssignmentExpression or ReplaceExpression or SwapExpression
                || Operands(expression).Exists(operand => HasOperandEffect(operand.Expression)));
    }
}