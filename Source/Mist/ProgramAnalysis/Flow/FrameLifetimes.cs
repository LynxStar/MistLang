using System.Collections.Immutable;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Flow;

/// <summary>
/// Ref-like values and ref aliases keep their frame restriction when introduced or rebound.
/// Joins keep the narrower fact: a local tied to the frame on either path stays tied afterward.
/// </summary>
internal sealed class FrameLifetimes(IReadOnlyDictionary<Pattern, Expression> scrutinees, RefLocalScopes? scopes = null)
    : IFlowLattice<ImmutableDictionary<LocalVariable, LocalFrame>>
{
    public static readonly ImmutableDictionary<LocalVariable, LocalFrame> Nothing =
        ImmutableDictionary.Create<LocalVariable, LocalFrame>(ReferenceEqualityComparer.Instance);

    public static IReadOnlyDictionary<Pattern, Expression> ScrutineesIn(IEnumerable<object> nodes)
    {
        var scrutinees = new Dictionary<Pattern, Expression>(ReferenceEqualityComparer.Instance);

        foreach(var node in nodes)
        {
            var tested = node switch
            {
                IsPatternExpression test => [(test.Pattern, test.Scrutinee)],
                SwitchExpression switched => switched.Arms.Select(arm => (arm.Pattern, switched.Scrutinee)),
                _ => [],
            };

            foreach(var (pattern, scrutinee) in tested)
            {
                foreach(var inner in BodyWalker.DescendantsAndSelf(pattern).OfType<Pattern>())
                {
                    scrutinees[inner] = scrutinee;
                }
            }
        }

        return scrutinees;
    }

    public ImmutableDictionary<LocalVariable, LocalFrame> Join(
        ImmutableDictionary<LocalVariable, LocalFrame> left, ImmutableDictionary<LocalVariable, LocalFrame> right)
    {
        var joined = left;

        foreach(var (local, frame) in right)
        {
            joined = joined.SetItem(local, joined.TryGetValue(local, out var other)
                ? new LocalFrame(other.Value ?? frame.Value, other.Referent ?? frame.Referent)
                : frame);
        }

        return joined;
    }

    public bool Same(ImmutableDictionary<LocalVariable, LocalFrame> left, ImmutableDictionary<LocalVariable, LocalFrame> right)
    {
        return left.Count == right.Count && left.All(entry => right.TryGetValue(entry.Key, out var other) && other == entry.Value);
    }

    public ImmutableDictionary<LocalVariable, LocalFrame> Transfer(ImmutableDictionary<LocalVariable, LocalFrame> state, FlowStep step)
    {
        if(step.Kind == FlowStepKind.Evaluate && SourceBinding.Of(step.Node) is { Kind: WriteKind.RefRebind, Local: var rebound } rebind)
        {
            var old = state.GetValueOrDefault(rebound);
            var origin = FrameScopes.Referent(rebind.Source, state);
            return state.SetItem(rebound, new LocalFrame(FrameScopes.Value(rebind.Source, state), origin ?? old.Referent));
        }

        var source = step switch
        {
            { Kind: FlowStepKind.Declare, Node: LocalDeclarationStatement { Initializer: var initializer } } => initializer,
            { Kind: FlowStepKind.Introduce, Node: ForEachStatement loop } => loop.Collection,
            { Kind: FlowStepKind.Introduce, Node: TupleDeconstructionStatement deconstruction } => deconstruction.Initializer,
            { Kind: FlowStepKind.Introduce, Node: WithBlockStatement with } => with.Value,
            { Kind: FlowStepKind.Bind, Node: Pattern pattern } => scrutinees.GetValueOrDefault(pattern),
            _ => null,
        };

        if(step.Variable is not { } local || step.Kind is not (FlowStepKind.Declare or FlowStepKind.Introduce or FlowStepKind.Bind))
        {
            return state;
        }

        var frame = source is null
            ? default
            : new LocalFrame(
                local.IsRef || RefStructs.Is(local.Type) ? FrameScopes.Value(source, state) : null,
                local.IsRef && step.Kind == FlowStepKind.Declare
                    ? FrameScopes.Referent(source, state) ?? (scopes?.RequiresScoped(local) == true ? $"local '{local.Name}'" : null)
                    : null);

        return frame == default ? state.Remove(local) : state.SetItem(local, frame);
    }
}

internal readonly record struct LocalFrame(string? Value, string? Referent);