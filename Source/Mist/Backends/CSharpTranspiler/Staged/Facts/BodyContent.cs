using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.Backends.CSharpTranspiler.Staged.Facts;

internal sealed record ArgumentInput(Expression? Source, Parameter? Parameter, IMistType? Target,
    ArgumentPassing Passing, bool Lent, CloneExpression? Copy, PlacePlan? Location);

internal sealed class CallPlan(MemberRun run)
{
    public object? Member => run.Member;
    public Expression? Receiver => run.Receiver.Source as Expression;
    public bool OnSelf => run.Receiver.Kind == ReceiverKind.Self;
    public bool Caught => run.Kind == RunKind.Caught;
    public bool Indirect => run.Kind == RunKind.Indirect;
    public bool Wait => run.Kind == RunKind.Wait;
    public IReadOnlyList<IMistType> TypeArguments => run.TypeArguments;
    public TypeSubstitution Closing => run.Closing;
    public IReadOnlyList<ArgumentInput> Inputs { get; } = [.. run.Inputs.Select(input =>
        new ArgumentInput(input.Source, input.Formal, input.Target, ProgramFacts.Transport(input.Mode), input.Mode == InputMode.Lent, input.Copy,
            input.Location is { } place ? new PlacePlan(place) : null))];

    public void Follow(Action receiver, Action<int, ArgumentInput> read, Action<int, ArgumentInput> transfer,
        Action<SlotCapture, int>? capture = null, Action? prepare = null)
    {
        foreach(var action in run.Order)
        {
            switch(action.Phase)
            {
                case CallPhase.Receiver:
                    receiver();
                    break;
                case CallPhase.Arguments:
                    prepare?.Invoke();
                    break;
                case CallPhase.Capture:
                    capture?.Invoke(action.Capture!, action.Index);
                    break;
                case CallPhase.Read:
                    read(action.Index, Inputs[action.Index]);
                    break;
                case CallPhase.Transfer:
                    transfer(action.Index, Inputs[action.Index]);
                    break;
                case CallPhase.Invoke:
                    return;
            }
        }

        throw new InvalidOperationException("Missing invocation in input order.");
    }
}

internal sealed record ListRead(int Offset, ListPatternElement? Element, Indexer? Getter, Property? Count);

internal sealed partial class BodyContent(FlowContent content)
{
    private readonly Dictionary<object, CallPlan> calls = new(ReferenceEqualityComparer.Instance);

    public CallPlan Call(object site)
    {
        if(!calls.TryGetValue(site, out var plan))
        {
            var run = content.Of(site).Runs.FirstOrDefault()
                ?? throw new UnsupportedConstructException($"unresolved call at {site.GetType().Name}");
            plan = new CallPlan(run);
            calls.Add(site, plan);
        }

        return plan;
    }

    public CallPlan? Operator(Expression site)
    {
        return content.Of(site).Runs is [{ Kind: RunKind.Operator or RunKind.Conversion }, ..] ? Call(site) : null;
    }

    public Property? Getter(object site)
    {
        return content.Of(site).Runs.FirstOrDefault(run => run.Kind == RunKind.Get)?.Member as Property;
    }

    public IReadOnlyList<SwitchArm> Arms(SwitchExpression selection)
    {
        return content.Of(selection).Pattern!.Arms;
    }

    public IReadOnlyList<object> Tests(object site)
    {
        return content.Of(site).Pattern!.Tests;
    }

    public IReadOnlyList<Pattern> Parts(Pattern pattern)
    {
        return content.Of(pattern).Pattern!.Parts;
    }

    public IEnumerable<ListRead> List(ListPattern list)
    {
        var reads = content.Of(list).Pattern!;
        if(reads.HasSlice && reads.Count)
        {
            throw new UnsupportedConstructException("list pattern with a slice or optional input");
        }

        foreach(var test in reads.Tests)
        {
            if(test is ListPosition item)
            {
                var getter = content.Of(item.Element).Runs.FirstOrDefault()?.Member as Indexer;
                yield return new ListRead(item.Offset, item.Element, getter, null);
            }
            else
            {
                yield return new ListRead(list.Elements.Count, null, null, Getter(list));
            }
        }
    }

    public ObservationPaths SharedPaths(IEnumerable<Pattern> patterns)
    {
        var (members, parts) = content.SharedPaths(patterns);
        return new ObservationPaths(members, parts);
    }
}