using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Rules;

internal sealed partial class FactFlow
{
    public FlowSolution<FactState> Solve(FlowGraph graph, FactState entry, IReadOnlyList<Parameter> parameters)
    {
        entry = Prepare(entry with { Unseen = holders.Unseen }, graph, parameters);
        return FlowSolution<FactState>.Solve(graph, this, entry);
    }

    private FactState Prepare(FactState state, FlowGraph graph, IReadOnlyList<Parameter> parameters)
    {
        var steps = graph.Blocks.SelectMany(block => block.Steps).Where(step => step.Kind is not (FlowStepKind.Run or FlowStepKind.Match or FlowStepKind.Select or FlowStepKind.End or FlowStepKind.EndSelection)).ToList();
        var declared = steps.Select(step => step.Node is LocalDeclarationStatement declaration ? declaration.Local : step.Variable).OfType<LocalVariable>().ToHashSet();
        var reads = steps.Select(step => step.Node).OfType<LocalReferenceExpression>().Where(read => !declared.Contains(read.Local));
        foreach(var read in reads)
        {
            _ = reading.Read(ref state, read);
        }

        foreach(var parameter in parameters.Where(parameter => (Requirement.OfType(parameter.Type) ?? Requirement.OfReal(parameter.Type)) is { Bounds.Length: > 0 }))
        {
            _ = reading.Symbol(ref state, new SymbolicBound(parameter.Name, ComparisonKind.Equal) { Named = parameter });
        }

        foreach(var test in graph.Blocks.SelectMany(block => block.Steps).Select(step => step.Node).OfType<IsPatternExpression>())
        {
            bind(test.Pattern, test.Scrutinee);
        }

        return state;

        void bind(Pattern pattern, Expression scrutinee)
        {
            if(pattern.Binding is { } binding)
            {
                state = state with { PatternSources = state.PatternSources.SetItem(binding, scrutinee) };
            }

            if(pattern is TypeTestPattern { Refinement: { } refinement })
            {
                bind(refinement, scrutinee);
            }
        }
    }
}