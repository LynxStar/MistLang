using System.Collections.Immutable;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;

namespace Mist.Tests.Helpers;

// Graphs and uses made by hand: a step says which calls it makes under the Tiers a run is trying, so the routine
// that checks a body is driven with no row of the uses table and every run of it can be counted.
internal sealed class BodyCheckFragments
{
    private readonly Dictionary<object, Func<BodyView, ImmutableArray<Call>>> made = [];
    private readonly Dictionary<object, FlowGraph> graphs = new(ReferenceEqualityComparer.Instance);

    public UsesFragments U { get; } = new();

    public int Passes { get; private set; }

    public BodyView? Last { get; private set; }

    public static Place This => BodyView.ThisPlace;

    public static Step Declare(LocalVariable name, params Place[] from)
    {
        return new Step(FlowStepKind.Declare, $"var {name.Name}", view =>
        {
            var lent = OwnershipTable.Lends(view.TierOf(name));

            return [Starting(name, from, lent ?? UseAction.Move, lent is null ? null : name, $"var {name.Name}", UseRole.Operand, view)];
        });
    }

    public static Step Bind(LocalVariable name, params Place[] from)
    {
        return new Step(FlowStepKind.Bind, $"is {name.Name}", view =>
            [Starting(name, from, OwnershipTable.Lends(view.TierOf(name)) ?? UseAction.Borrow, name, $"is {name.Name}", UseRole.Operand, view)]);
    }

    public static Step Install(LocalVariable binding, bool takes, params Place[] from)
    {
        return new Step(FlowStepKind.Run, $"with {binding.Name}", view =>
        {
            var action = takes ? UseAction.Move : OwnershipTable.Lends(view.TierOf(binding)) ?? UseAction.Borrow;

            return [Starting(binding, from, action, takes ? null : binding, $"with {binding.Name}", UseRole.Installed, view)];
        });
    }

    public static Step Use(string label, Place place, UseAction action, object? until = null, UseRole role = UseRole.Operand)
    {
        return new Step(FlowStepKind.Evaluate, label, view => [Call.Of(new Use(place, view.HolderOf(place), action, label, until, role))]);
    }

    public static Step Does(string label, Func<BodyView, ImmutableArray<Call>> calls, FlowStepKind kind = FlowStepKind.Evaluate)
    {
        return new Step(kind, label, calls);
    }

    public LocalVariable Name(string name, string? tier = null, IMistType? type = null)
    {
        var written = tier switch
        {
            null => default,
            "borrowed ref" => new ParameterModifier(false, true, OwnershipKind.Borrowed),
            _ => LendFragments.Tier(tier),
        };

        return new LocalVariable(name, type ?? U.Gauge) { Ownership = written.Ownership, IsRef = written.IsRef, IsReadonly = written.IsReadonly };
    }

    public T Root<T>(T root, params Step[] steps)
        where T : class
    {
        var entry = new FlowBlock(0);
        var exit = new FlowBlock(1);
        entry.Successors.Add(exit);

        foreach(var step in steps)
        {
            made.Add(step.Node, step.Calls);
            entry.Steps.Add(new FlowStep(step.Kind, step.Node));
        }

        graphs.Add(root, new FlowGraph(entry, exit, [entry, exit], [], new Dictionary<object, FlowGraph>()));

        return root;
    }

    public CheckedBody Body(Holder self, params Step[] steps)
    {
        var root = Root(HandBuiltModel.Block(), steps);

        return new CheckedBody("member", [root], self) { Body = root };
    }

    public void Answers(object node, Func<BodyView, ImmutableArray<Call>> calls)
    {
        made.Add(node, calls);
    }

    public BodyFindings Check(CheckedBody body)
    {
        return BodyCheck.Check(new FlowGraphs(), body, Signatures.Empty, U.F.Clones(), Asked, root => graphs[root]);
    }

    public static string[] Refused(BodyFindings findings)
    {
        return [.. findings.Uses.Select(found => (string)found.Refusal.Use.At)];
    }

    private static Call Starting(LocalVariable name, Place[] from, UseAction action, object? until, string at, UseRole role, BodyView view)
    {
        return new Call { Uses = [.. from.Select(place => new Use(place, view.HolderOf(place), action, at, until, role))], Starts = [new Place(name)] };
    }

    private ImmutableArray<Call> Asked(FlowStep step, BodyView view)
    {
        if(!ReferenceEquals(view, Last))
        {
            Passes++;
            Last = view;
        }

        return made[step.Node](view);
    }

    internal sealed record Step(FlowStepKind Kind, object Node, Func<BodyView, ImmutableArray<Call>> Calls);
}