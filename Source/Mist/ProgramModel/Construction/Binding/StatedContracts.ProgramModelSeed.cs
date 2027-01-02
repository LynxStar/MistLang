using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal interface IStatedReading
{
    IReadOnlyList<IMistType> Arguments { get; }
}

internal interface IStatedFacts
{
    int? AbsorbingSlot(IMethod candidate);
    bool AcceptsSpread(IMethod candidate, int written, int position);
    bool HasSlot(IMethod candidate, int written);
    bool IsDependent(ITypeParameter slot);
    bool IsPack(ITypeParameter slot);
    bool IsSpread(IMistType argument);
    bool IsFailed(IMistType argument);
    bool IsValue(IMistType argument);
}

internal interface IStatedReadings
{
    IStatedReading Resolve();
    IStatedReading TryShared();
    void ReplayShared();
    IStatedReading TryFor(IMethod candidate);
    IReadOnlyList<IMistType>? Pack(IMethod candidate, int absorbing, IReadOnlyList<IMistType> written);
    IStatedReading Packed(IStatedReading reading, IReadOnlyList<IMistType> bound);
    IStatedReading? Of(IMethod candidate);
    void Keep(IMethod candidate, IStatedReading reading);
    void Forget(IMethod candidate);
}

internal interface IStatedAttempt
{
    bool IsSilent { get; }
    bool IsDecided { get; }
    void Apply(bool report);
    void Commit();
}

internal interface IStatedAttempts
{
    bool SharedSpreads { get; }
    IStatedAttempt? Shared { get; }
    IStatedAttempt? Of(IMethod selected);
    IReadOnlyList<IStatedAttempt> All();
}