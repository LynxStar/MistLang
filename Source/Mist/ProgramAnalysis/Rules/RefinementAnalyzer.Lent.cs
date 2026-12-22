using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

internal sealed partial class RefinementAnalyzer
{
    private static void JudgeLent(AnalysisContext context)
    {
        var chains = context.Types.OfType<ConcreteType>().SelectMany(type => type.ConstructorsList)
            .Where(constructor => constructor.DeclarationNode is { } declared && context.IsInSource(declared));
        var calls = context.Nodes.Where(node => node is not InvocationExpression call || !context.HasFailure(call.Receiver));
        foreach(var (lent, reference) in calls.Concat(chains).SelectMany(LentStorage.Of))
        {
            NeedKept(context, lent, reference);
        }

        foreach(var root in context.Bodies.Where(root => LentStorage.LendsReturns(root.Member)))
        {
            foreach(var returned in context.GraphOf(root).Blocks.SelectMany(block => block.Steps).Select(step => step.Node).OfType<ReturnStatement>().Distinct())
            {
                if(returned is { IsRef: true, Value: { } value, TargetType: { } target })
                {
                    NeedKept(context, value, target);
                }
            }
        }
    }

    private static void NeedKept(AnalysisContext context, Expression lent, IMistType reference)
    {
        var holder = LentStorage.Holder(lent);
        if(lent.Type is ErrorType || StorageLocations.NotALocation(SlotBorrowArguments.Location(lent)) is not null
            || Assignability.JudgeByReference(holder, reference) is not null || LentStorage.Keeps(holder, reference))
        {
            return;
        }

        var predicate = new NameValue(RefinementFindings.Describe(holder));
        if(Requirement.IsAnonymous(holder))
        {
            var name = new NameValue(RefinementFindings.Display(lent));
            context.Report(ProgramAnalysisDiagnostics.ConstraintUnproven, lent.Node, [lent], name, predicate, name, RefinementFindings.Case(null));
        }
        else if(Requirement.Refined(reference) is not null)
        {
            context.Report(
                ProgramAnalysisDiagnostics.RefinementNotImplied, lent.Node, [lent], RefinementFindings.Snapshot(reference), RefinementFindings.Snapshot(holder),
                new NameValue(RefinementFindings.Describe(reference)), predicate, RefinementFindings.Case(null));
        }
        else
        {
            context.Report(
                ProgramAnalysisDiagnostics.RefinementUnproven, lent.Node, [lent], RefinementFindings.Snapshot(reference), RefinementFindings.Snapshot(holder), predicate,
                RefinementFindings.Case(null));
        }
    }
}