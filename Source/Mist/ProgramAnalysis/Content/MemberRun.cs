using System.Collections.Immutable;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.ProgramAnalysis.Content;

internal enum ReceiverKind
{
    None,
    Self,
    Explicit,
    Callable,
    Fresh,
    Enumerator,
    Projection,
}

internal readonly record struct RunReceiver(ReceiverKind Kind, object? Source = null);

internal enum RunKind
{
    Call,
    Indirect,
    Caught,
    Construct,
    Delegate,
    Get,
    Set,
    Operator,
    Conversion,
    Clone,
    Callback,
    Advance,
    Current,
    Dispose,
    Drop,
    Deferred,
    Wait,
}

internal sealed record MemberRun(object Site, RunKind Kind, object? Member, RunReceiver Receiver, ImmutableArray<BoundInput> Inputs)
{
    public ImmutableArray<InputAction> Order { get; init; } = [];

    public Method? Implementation { get; init; }

    public IReadOnlyList<IMistType> Context { get; init; } = [];

    public IReadOnlyList<IMistType> TypeArguments { get; init; } = [];

    public TypeSubstitution Closing { get; init; } = TypeSubstitution.Empty;

    public IMistType? RelocationLength { get; init; }

    public bool Query { get; init; }

    public bool Association { get; init; }

    public bool Conditional { get; init; }

    public object? EntryPoint(object? member)
    {
        return member switch
        {
            Property property => Kind == RunKind.Set ? property.Setter : property.Getter,
            Indexer indexer => Kind == RunKind.Set ? indexer.Setter : indexer.Getter,
            Method method => method.SourceDeclaration ?? method.DefaultDeclaration ?? method,
            _ => member,
        };
    }

    public IEnumerable<BoundInput> For(Parameter formal)
    {
        var declaration = (Member as Method)?.SourceDeclaration;
        return Inputs.Where(input => ReferenceEquals(input.Formal, formal)
            || (input.Ordinal >= 0 && ReferenceEquals(declaration?.ParametersList.ElementAtOrDefault(input.Ordinal), formal)));
    }

    public Expression? ReceiverExpression => Receiver.Source as Expression;

    public IEnumerable<int> Forwarded => Order.Where(action => action.Phase == CallPhase.Transfer).Select(action => action.Index);

    public void Follow(Action receiver, Action<int, BoundInput> read, Action<int, BoundInput> transfer,
        Action<SlotCapture, int>? capture = null, Action? prepare = null)
    {
        foreach(var action in Order)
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