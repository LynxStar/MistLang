using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.ProgramAnalysis.Content;

internal enum InputMode
{
    Value,
    Readonly,
    Writable,
    Output,
    Lent,
    Clone,
    Open,
}

internal enum InputRole
{
    Argument,
    EmptySpread,
    Default,
    Generated,
    SetterValue,
    Forwarded,
}

internal sealed record BoundInput(
    InputRole Role, int Index, Expression? Source, Parameter? Formal, int Ordinal,
    int? PackIndex, IMistType? Target, bool? WrittenRef, InputMode Mode)
{
    public FlowPlace? Location { get; init; }

    public CloneExpression? Copy => Mode == InputMode.Clone ? Source as CloneExpression : null;

    public int? Projection { get; init; }

    public object? GeneratedBy { get; init; }
}

internal enum CallPhase
{
    Receiver,
    Arguments,
    Capture,
    Read,
    Transfer,
    Invoke,
}

internal readonly record struct InputAction(CallPhase Phase, int Index = -1, SlotCapture? Capture = null);

internal sealed record InputPack(Parameter Formal, int Ordinal, IMistType Type, bool Whole);