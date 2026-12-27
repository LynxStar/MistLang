using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;
using ConstructionFact = Mist.ProgramAnalysis.Flow.ConstructionFact;
using Holding = Mist.ProgramAnalysis.Flow.Holding;
using LifetimeRelease = Mist.ProgramAnalysis.Flow.LifetimeRelease;

namespace Mist.ProgramAnalysis.Content;

internal readonly record struct EntryHold(object Owner, LifetimeRelease Release, Holding State);

internal sealed record PatternHold(Pattern Pattern, LocalVariable Binding, object? Source, LifetimeRelease Release, bool Resumes);

internal readonly record struct LocalHold(LifetimeRelease Release, bool BeforeInitializer, bool Acquired, bool UsedTask);

internal readonly record struct StorageHold(InstanceStorage Slot, IMistType Type, LifetimeRelease Release);

internal readonly record struct ReplacementDuty(object? Owner, ConstructionFact Before, bool TestPresence, bool InstallOnFailure)
{
    public bool Conditional => Before == ConstructionFact.PathDependent;
}

internal readonly record struct LoanScope(IReadOnlyList<Expression> Scope, IReadOnlyList<Expression> Evaluation);

internal abstract record ElementChange
{
    public sealed record Empty : ElementChange;
    public sealed record Replace : ElementChange;
    public sealed record Accept(int Item) : ElementChange;
    public sealed record Remove(Method Search, Method At) : ElementChange;
}

internal sealed record ReleasedInput(object Site);

internal abstract record ValueEnding
{
    public sealed record Present(IMistType Payload) : ValueEnding;

    public sealed record Alternatives(IReadOnlyList<IMistType> Payloads) : ValueEnding;

    public sealed record ResultPayload(IMistType? Success, IMistType? Failure) : ValueEnding;

    public sealed record Await(IMistType Result, bool EndResult) : ValueEnding;

    public sealed record Call(Method Drop, IMistType Result, bool EndResult, bool Recursive) : ValueEnding;

    public sealed record Elements(Property? Count, IMistType Element) : ValueEnding;

    public sealed record Storage(ConcreteType Owner) : ValueEnding;
}

/// <summary>
/// What a swap leaves its slot holding. A relevant value may already have been handed on along only some paths, and
/// then the slot receiving it takes the answer its source kept at run time.
/// </summary>
internal readonly record struct SwappedHolding(object Owner, object? Source, Holding Holding);

internal static class LifetimeStates
{
    extension(Holding state)
    {
        public bool IsOwned => state == Holding.Owned;
        public bool IsUnowned => state == Holding.Unowned;
        public bool IsConditional => state == (Holding.Owned | Holding.Unowned);
    }

    extension(LifetimeRelease release)
    {
        public bool IsOwed => release != LifetimeRelease.None;
        public bool IsGuarded => release == LifetimeRelease.Guarded;
    }
}