using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

internal sealed class ResultAnalyzer : IProgramAnalyzer
{
    public string Id => "result-contracts";

    public void Analyze(AnalysisContext context)
    {
        foreach(var node in context.Nodes)
        {
            if(node is ExpressionStatement statement && JudgeDiscard(statement) is { } discard)
            {
                context.Report(discard, statement.Expression.Node, [statement.Expression]);
            }
            else if(node is ResultPropagationExpression propagation
                && JudgePropagation(propagation.Result.Error, propagation.FailureReturn.TargetType, context.Model.TypeInterner) is { } refusal)
            {
                context.Report(refusal, propagation.Node, [propagation, propagation.ErrorValue, propagation.FailureReturn.Value!]);
            }
            else if(node is TuplePattern { CorrelatedInput: not null, Constituent: null } tuple)
            {
                context.Report(ProgramAnalysisDiagnostics.TupleCorrelationUnproven, tuple.Node, []);
            }
        }

        var lifted = new LiftedReturns(context.Graphs, context.GraphOf);
        var effects = new FieldEffects(context.Graphs);
        foreach(var root in context.Bodies)
        {
            if(BodyWalker.DescendantsAndSelf(root.Root).OfType<ResultIdentityExpression>().Any())
            {
                ResultErrorFlow.Judge(root.Root, context, ResultTagFlow.Proven(context.Graphs, root.Root, context.GraphOf(root), lifted, effects));
            }
        }
    }

    public static MistDiagnostic? JudgeDiscard(ExpressionStatement statement)
    {
        if(statement.IsExplicitDiscard || statement.Expression is AssignmentExpression or CompoundAssignmentExpression or ReplaceExpression)
        {
            return null;
        }

        return EstablishesResult(statement.Expression.Type) ? ProgramAnalysisDiagnostics.DiscardedResult : null;
    }

    private static bool EstablishesResult(IMistType type, HashSet<TypeParameter>? seen = null)
    {
        type = Ancestry.Unwrap(type);
        if(type is UnionType union)
        {
            return union.Constituents.Any(constituent => EstablishesResult(constituent, seen));
        }

        if(type is not TypeParameter parameter)
        {
            return ResultTypes.Of(type) is not null;
        }

        seen ??= [];
        return seen.Add(parameter) && parameter.ConstraintsList.Exists(constraint =>
            constraint is TypeConstraint bound && EstablishesResult(bound.ConstraintType, seen));
    }

    public static MistDiagnostic? JudgePropagation(IMistType error, IMistType? returnType, TypeInterner interner)
    {
        if(returnType is null || OptionalUnion.IsVoid(returnType))
        {
            return ProgramAnalysisDiagnostics.ResultPropagationDestination;
        }

        var destination = ResultTypes.Of(returnType)?.Error ?? returnType;
        return ResultTypes.Fits(error, destination, interner) ? null : ProgramAnalysisDiagnostics.ResultPropagationError;
    }
}