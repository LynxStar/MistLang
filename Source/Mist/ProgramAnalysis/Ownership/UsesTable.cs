using System.Collections.Frozen;
using System.Collections.Immutable;
using Mist.ProgramAnalysis.Flow;

namespace Mist.ProgramAnalysis.Ownership;

/// <summary>
/// The uses table of the ownership-v3 design ("Every node kind"): one row for each model node kind, and the
/// only code of the check that looks at what a statement is. The rows are split across files by node family
/// and stay one table with this one way in, so a file that judges a construct outside a row is not part of
/// the check.
/// </summary>
internal static partial class UsesTable
{
    private static readonly FrozenDictionary<Type, Row> Rows = new[] { Calls(), Stores(), Nested(), Declarations(), Patterns(), Others() }
        .SelectMany(rows => rows)
        .ToDictionary(row => row.Kind)
        .ToFrozenDictionary();

    internal static IReadOnlyCollection<Row> All => Rows.Values;

    public static Stands Operand(object node, BodyView view)
    {
        return RowOf(node).Operand(node, view);
    }

    public static ImmutableArray<Call> Of(FlowStep step, BodyView view)
    {
        var calls = Marked(step.Kind switch
        {
            FlowStepKind.Assume => view.HasTrackedElementStores ? ProvingSlot(step, view) : [],
            FlowStepKind.AssumePresence => [],
            FlowStepKind.End or FlowStepKind.EndSelection or FlowStepKind.Leave => Ends(step, view),
            _ => RowOf(step.Node).Uses(step, view),
        }, view);

        if(!view.HasTrackedElementStores)
        {
            return calls;
        }

        var preserves = step.Kind switch
        {
            FlowStepKind.Evaluate or FlowStepKind.Run => RowOf(step.Node).PreservesGuards?.Invoke(step, view) == true,
            FlowStepKind.Assume or FlowStepKind.AssumePresence or FlowStepKind.End or FlowStepKind.EndSelection
                or FlowStepKind.Match or FlowStepKind.Select => true,
            _ => false,
        };

        return preserves ? calls : [.. calls, ForgetSlotFacts];
    }

    private static ImmutableArray<Call> Marked(ImmutableArray<Call> calls, BodyView view)
    {
        return [.. calls.Select(call => call.Uses.Any(use => IsInstalledValue(use.Place, view))
            ? call with { Uses = [.. call.Uses.Select(use => use with { InstalledValue = IsInstalledValue(use.Place, view) })] }
            : call)];
    }

    private static Row RowOf(object node)
    {
        return Rows.TryGetValue(node.GetType(), out var row) ? row : throw Row.Missing(node.GetType());
    }
}