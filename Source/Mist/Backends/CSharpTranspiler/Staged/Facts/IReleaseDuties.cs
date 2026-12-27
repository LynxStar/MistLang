using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Staged.Facts;

internal enum ReleaseWhen
{
    None,
    AtExit,
    Guarded,
}

internal enum ConstructionState
{
    PathDependent,
    Empty,
    Constructed,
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

internal interface IReleaseDuties
{
    IEnumerable<Field> ReplacedFields { get; }

    ReleaseWhen OfReceiver();

    bool Holds(Parameter parameter, IMistType closed);

    ReleaseWhen Of(Parameter parameter, IMistType closed);

    OwnershipState EntryOf(Parameter parameter);

    ReleaseWhen Of(LocalDeclarationStatement declaration, IMistType closed);

    bool TaskUsed(LocalDeclarationStatement declaration);

    bool FilledLate(LocalDeclarationStatement declaration);

    bool EndsInStorage(IMistType type);

    bool EndsStorage(IMistType type);

    IEnumerable<(InstanceStorage Slot, IMistType Type, ReleaseWhen Release)> OfStorage();

    ReleaseWhen OfHeld(Expression operand, IMistType closed);

    bool EndsAtStatement(Expression value, IMistType closed);

    bool Replaces(AssignmentExpression assignment, IMistType closed, out object? owner);

    ConstructionState ConstructionBefore(AssignmentExpression assignment);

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