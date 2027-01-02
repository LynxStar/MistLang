using Mist.Generated;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal static partial class PatternBinder
{
    private static TuplePattern? BindCorrelatedTuple(
        TuplePositionalPatternPrimaryPatternNode node, List<PatternNode> nodes, UnionType input,
        bool bindingsPermitted, BindingContext ctx, BuilderContext context, bool failed)
    {
        var steps = new TupleSteps(nodes, bindingsPermitted, ctx, context, failed);
        if(TuplePatternPlan.Correlate(input, nodes.Count, ErrorType.Instance, steps) is not { } plan)
        {
            return null;
        }

        return new TuplePattern(node, steps.Elements, plan.NarrowedType, testedType: null, binding: null)
        {
            CorrelatedInput = input,
            Constituent = plan.Constituent,
            IsFailed = steps.IsFailed,
        };
    }

    private sealed class TupleSteps(List<PatternNode> nodes, bool bindingsPermitted, BindingContext ctx, BuilderContext context, bool failed) : ITuplePatternSteps
    {
        public List<Pattern> Elements { get; } = new(nodes.Count);

        public bool IsFailed => failed || Elements.Any(element => element.IsFailed);

        public bool BindElement(int index, IMistType type)
        {
            if(Bind(nodes[index], type, bindingsPermitted, ctx, context, failed) is not { } pattern)
            {
                return false;
            }

            Elements.Add(pattern);
            return true;
        }

        public bool MayMatch(int index, IMistType type)
        {
            return TupleCorrelation.MayMatch(Elements[index], type);
        }

        public IMistType Unrefined(IMistType type)
        {
            return Requirement.Unrefined(type);
        }

        public IMistType Union(IReadOnlyList<IMistType> types)
        {
            return context.ProgramModel.TypeInterner.GetOrCreateUnionType(types);
        }
    }
}