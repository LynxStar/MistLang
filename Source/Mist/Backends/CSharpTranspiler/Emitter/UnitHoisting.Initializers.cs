using Mist.ProgramAnalysis;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class UnitHoisting
{
    internal static Hoisting BeforeInitializerReceivers(
        Expression initializer, IReadOnlySet<Expression> receivers, out InitializerCut? cut, bool location = false, bool readOnly = false)
    {
        var prefix = new List<Operand>();
        var reading = location ? (readOnly ? Reading.ReadonlyLocation : Reading.Location) : Reading.Value;
        cut = FindReceiverPrefix(initializer, reading, receivers, prefix);
        var suspension = cut is null ? prefix.FindLastIndex(operand => BodyEmitter.ContainsAwait(operand.Expression)) : prefix.Count - 1;
        var planner = new Planner(initializer, branchTaken: false);
        if(suspension >= 0)
        {
            _ = planner.VisitAll(prefix.GetRange(0, suspension + 1), suspensionIndex: suspension);
        }

        return new Hoisting(planner.Steps, planner.Unplaced);
    }

    internal static bool ReachesInitializerReceiver(object node, IReadOnlySet<Expression> receivers)
    {
        return node switch
        {
            Expression expression when Substitution(expression) is not null => false,
            Expression expression when receivers.Contains(expression) => true,
            LambdaExpression or AsyncBlockExpression or Block or AsyncExpression { IsLift: true } => false,
            _ => BodyWalker.ChildrenOf(node).Any(child => ReachesInitializerReceiver(child, receivers)),
        };
    }

    private static InitializerCut? FindReceiverPrefix(
        Expression root, Reading reading, IReadOnlySet<Expression> receivers, List<Operand> prefix)
    {
        if(BodyEmitter.HasInitializerCapturePrelude(root))
        {
            return new InitializerCut(root, IsLocationReading(reading), reading == Reading.ReadonlyLocation, InitializerCutKind.Captures);
        }

        var operands = Operands(root, reading);
        var count = root is NewExpression creation ? creation.Arguments.Count : operands.Count;
        var start = prefix.Count;
        for(var index = 0; index < count; index++)
        {
            var operand = operands[index];
            if(operand.Conditional)
            {
                if(root is SwitchExpression or CoalesceExpression or InvocationExpression { Receiver: MemberAccessExpression { IsConditional: true } }
                    or BinaryExpression { OperatorKind: BinaryOperatorKind.LogicalAnd or BinaryOperatorKind.LogicalOr }
                    && operands.Skip(index).Any(part => ReachesInitializerReceiver(part.Expression, receivers)))
                {
                    prefix.RemoveRange(start, prefix.Count - start);
                    return new InitializerCut(root, IsLocationReading(reading), reading == Reading.ReadonlyLocation, InitializerCutKind.Branch);
                }

                break;
            }

            if(ReachesInitializerReceiver(operand.Expression, receivers))
            {
                return FindReceiverPrefix(operand.Expression, operand.Reading, receivers, prefix);
            }

            prefix.Add(operand);
        }

        if(root is NewExpression && operands.Skip(count).Any(part => ReachesInitializerReceiver(part.Expression, receivers)))
        {
            prefix.RemoveRange(start, prefix.Count - start);
            return new InitializerCut(root, Location: false, ReadOnly: false, InitializerCutKind.Branch);
        }

        if(!receivers.Contains(root))
        {
            return null;
        }

        prefix.RemoveRange(start, prefix.Count - start);
        return new InitializerCut(root, Location: false, ReadOnly: false, InitializerCutKind.Acquire);
    }

    internal enum InitializerCutKind
    {
        Acquire,
        Branch,
        Captures,
    }

    internal sealed record InitializerCut(Expression Expression, bool Location, bool ReadOnly, InitializerCutKind Kind);
}