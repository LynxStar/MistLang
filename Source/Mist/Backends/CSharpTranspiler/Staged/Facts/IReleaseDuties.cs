using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;

namespace Mist.Backends.CSharpTranspiler.Staged.Facts;

internal enum ReleaseWhen
{
    None,
    AtExit,
    Guarded,
}

internal enum OwnershipState
{
    Unknown,
    Owned,
    Unowned,
    Conditional,
}

internal readonly record struct SwapSide(object Owner, object? Source, OwnershipState Holding);

internal readonly record struct OwnershipMark(object Owner, bool Owned, InvocationExpression? Gate, bool Conditional);

internal partial interface IReleaseDuties
{
    IEnumerable<Field> ReplacedFields { get; }

    ReleaseWhen OfReceiver();

    ReleaseWhen Of(Parameter parameter);

    OwnershipState EntryOf(Parameter parameter);

    IEnumerable<(InstanceStorage Slot, IMistType Type, ReleaseWhen Release)> OfStorage();

    ReleaseWhen OfHeld(Expression operand);

    bool EndsAtStatement(Expression value);

    bool Lends(object? value);

    IReadOnlyList<OwnershipMark> MarksAfter(Expression expression, bool atArgument = false);

    bool Marks(object? at, object owner, bool owned);

    bool Rearms(object? at, object owner);

    bool Fills(object? at, object owner);

    IReadOnlyList<SwapSide> SwappedAt(SwapExpression swap);

    SwapSide? Swapped(object? at, object owner);

    bool? FieldHeldOnEntry(object owner);

    bool ChainHandsOn();

    bool StoresInto(object? at, object owner);

    bool Delivers(object? at, object owner);

    bool Builds(object? owner);
}