using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class UnitHoisting
{
    private static bool RunsAhead(Operand operand)
    {
        return operand.FillsNoSlot && !BodyEmitter.IsBoundCallOperand(operand.Expression) && !IsStable(operand.Expression);
    }

    internal static bool RunsInline(Expression expression)
    {
        return expression is NewExpression or InvocationExpression
            && !(expression is InvocationExpression call && YieldsNothing(call))
            && Operands(expression).Exists(RunsAhead);
    }

    internal static IReadOnlyList<Step> PlanInline(Expression expression)
    {
        if(!RunsInline(expression) || expression is InvocationExpression { Receiver: MemberAccessExpression { IsConditional: true } })
        {
            return [];
        }

        var operands = Operands(expression);
        return new Planner(null, branchTaken: false).InlineAhead(operands, operands.FindLastIndex(RunsAhead));
    }

    private static bool RunsEmptySpread(Expression expression)
    {
        return Operands(expression).Exists(operand => RunsAhead(operand) || RunsEmptySpread(operand.Expression));
    }

    private static bool KeepsSpreadsInline(Expression expression)
    {
        var value = expression switch
        {
            CompoundAssignmentExpression { IncrementForm: IncrementForm.None } compound => compound.Value,
            AssignmentExpression { IsCoalescing: false } assignment when BodyEmitter.ReturnsLocation(assignment.Target) => assignment.Value,
            _ => null,
        };
        return value is not null && RunsEmptySpread(value) && !BodyEmitter.ContainsAwait(expression)
            && !NeedsSequencing(expression, inlineSpreads: true);
    }

    private static bool MayChange(Operand operand, IEnumerable<Operand> following)
    {
        if(IsLocationReading(operand.Reading))
        {
            return false;
        }

        var later = following.Select(next => next.Expression).ToList();
        return BodyWalker.DescendantsAndSelf(operand.Expression).Any(node => node switch
        {
            LocalReferenceExpression { Local: var local } => local.IsRef
                || (local.Parameter is { } parameter && LendingConvention.PassesLocation(parameter))
                || later.Any(next => Mentions(next, local)) || MayBeWrittenElsewhere(local),
            ThisExpression self => IsStructInstance(self.Type),
            _ => false,
        });
    }

    internal static bool ChangesLater(Expression value, IEnumerable<Expression> following)
    {
        if(value is not LocalReferenceExpression { Local: var local })
        {
            return false;
        }

        var later = following.SelectMany(BodyWalker.DescendantsAndSelf).ToList();
        return later.Exists(node => Writes(node, local)) || StructWrites.To(local, following)
            || (later.Exists(node => RunsCode(node) || UnseenWrites.Stores(node, EmissionFlow.Graphs.Compounds).Any())
                && (local.IsRef || (local.Parameter is { } parameter && LendingConvention.PassesLocation(parameter)) || MayBeWrittenElsewhere(local)));
    }

    private static bool RunsCode(object node)
    {
        return node is InvocationExpression or NewExpression or PropertyReferenceExpression or ExtensionPropertyAccessExpression or IndexExpression { Indexer: not null }
            or MemberAccessExpression { Member: PropertyResult } or BinaryExpression { Operator.IsSupplied: false }
            or UnaryExpression { Operator.IsSupplied: false } or PropertySubpattern { Member: PropertyResult { Property.Getter.IsAuto: false } };
    }

    private static bool MayBeWrittenElsewhere(LocalVariable local)
    {
        return body is not null && BodyWalker.DescendantsAndSelf(body).Any(node => node switch
        {
            LocalDeclarationStatement { Local.IsRef: true } alias => Mentions(alias, local),
            LambdaExpression or LocalFunctionStatement or AsyncBlockExpression or AsyncExpression { IsLift: true }
                => BodyWalker.DescendantsAndSelf(node).Any(inner => Writes(inner, local)) || StructWrites.To(local, [node]),
            _ => false,
        });
    }

    private static bool Writes(object node, LocalVariable local)
    {
        return UnseenWrites.Stores(node, EmissionFlow.Graphs.Compounds).Any(store => Mentions(store.Target, local))
            || (node is InvocationExpression call
                && ((call.Receiver is MemberAccessExpression { Receiver: var receiver } && IsStructInstance(receiver.Type) && Mentions(receiver, local))
                    || call.Arguments.Any(argument => LendingConvention.LendsStorage(argument.Type) && Mentions(argument, local))));
    }

    private static bool Mentions(object node, LocalVariable local)
    {
        return BodyWalker.DescendantsAndSelf(node).OfType<LocalReferenceExpression>().Any(reference => ReferenceEquals(reference.Local, local));
    }

    private sealed partial class Planner
    {
        public IReadOnlyList<Step> InlineAhead(List<Operand> operands, int last)
        {
            for(var i = 0; i <= last; i++)
            {
                var operand = operands[i];
                if(operand.FillsNoSlot && !RunsAhead(operand))
                {
                    continue;
                }

                var value = operand.Expression is SpreadExpression spread ? operand with { Expression = spread.Operand } : operand;
                Steps.AddRange(Spills(value, captureLocal: MayChange(value, operands.Skip(i + 1))));
            }

            return Steps;
        }

        private bool RunAhead(Operand operand, bool inlineClones, bool spillAwait)
        {
            if(!RunsAhead(operand))
            {
                return false;
            }

            if(!Visit(operand.Expression, isValue: true, operand.Reading, inlineClones, spillAwait)
                || !ReferenceEquals(Steps[^1].Expression, operand.Expression) || Steps[^1].Kind == StepKind.Defer)
            {
                Steps.AddRange(Spills(operand));
            }

            return true;
        }
    }
}