using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Content;

internal readonly record struct EntryHold(object Owner, LifetimeRelease Release, Holding State);

internal readonly record struct LocalHold(LifetimeRelease Release, bool BeforeInitializer, bool Acquired, bool UsedTask);

internal readonly record struct StorageHold(InstanceStorage Slot, IMistType Type, LifetimeRelease Release);

internal readonly record struct ReplacementDuty(object? Owner, ConstructionFact Before, bool TestPresence, bool InstallOnFailure);

internal readonly record struct LoanScope(IReadOnlyList<Expression> Scope, IReadOnlyList<Expression> Evaluation);

internal abstract record ValueEnding
{
    public sealed record Present(IMistType Payload) : ValueEnding;

    public sealed record Await(IMistType Result, bool EndResult) : ValueEnding;

    public sealed record Call(Method Drop, IMistType Result, bool EndResult, bool Recursive) : ValueEnding;

    public sealed record Storage(ConcreteType Owner) : ValueEnding;
}

/// <summary>
/// What a swap leaves its slot holding. A relevant value may already have been handed on along only some paths, and
/// then the slot receiving it takes the answer its source kept at run time.
/// </summary>
internal readonly record struct SwappedHolding(object Owner, object? Source, Holding Holding);