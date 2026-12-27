using System.Collections.Immutable;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;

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

    public bool Conditional { get; init; }

    public IEnumerable<BoundInput> For(Parameter formal)
    {
        var declaration = (Member as Method)?.SourceDeclaration;
        return Inputs.Where(input => ReferenceEquals(input.Formal, formal)
            || (input.Ordinal >= 0 && ReferenceEquals(declaration?.ParametersList.ElementAtOrDefault(input.Ordinal), formal)));
    }
}