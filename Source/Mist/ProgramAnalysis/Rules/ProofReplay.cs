using System.Collections.Immutable;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramAnalysis.Rules;

internal sealed record ProofReplay
{
    public static readonly ProofReplay Empty = new();

    private ImmutableHashSet<Expression> Required { get; init; } = ImmutableHashSet.Create<Expression>(ReferenceEqualityComparer.Instance);

    public ImmutableDictionary<Expression, FactState> Evaluated { get; private init; } = ImmutableDictionary.Create<Expression, FactState>(ReferenceEqualityComparer.Instance);

    public ImmutableHashSet<Expression> Refused { get; private init; } = ImmutableHashSet.Create<Expression>(ReferenceEqualityComparer.Instance);

    public static ProofReplay For(IEnumerable<FlowStep> reached)
    {
        var parts = reached.SelectMany(step => SlotIdentity.Parts(step.Node)).ToHashSet(ReferenceEqualityComparer.Instance);
        var required = reached.Where(step => step.Kind == FlowStepKind.Evaluate).Select(step => step.Node)
            .OfType<Expression>().Where(value => parts.Contains(value) || SlotReads.HasTupleSlots(value.Type));
        return Empty with { Required = Empty.Required.Union(required) };
    }

    public ProofReplay After(FlowStep step, FactState state)
    {
        return step is { Kind: FlowStepKind.Evaluate, Node: Expression value } && Required.Contains(value)
            ? this with { Evaluated = Evaluated.SetItem(value, state) }
            : this;
    }

    public ProofReplay Refusing(IEnumerable<Expression> expressions)
    {
        return this with { Refused = Refused.Union(expressions) };
    }

    public FactState? Snapshot(Expression operand)
    {
        if(!Required.Contains(operand))
        {
            return null;
        }

        return Evaluated.TryGetValue(operand, out var snapshot) ? snapshot
            : throw new InvalidOperationException("A required operand has not been evaluated before its proof.");
    }
}