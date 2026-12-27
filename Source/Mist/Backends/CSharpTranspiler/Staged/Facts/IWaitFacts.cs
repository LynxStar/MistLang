using System.Collections.Immutable;
using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.ProgramModel.Contracts.Types;

namespace Mist.Backends.CSharpTranspiler.Staged.Facts;

internal interface IWaitFacts
{
    ImmutableHashSet<MethodKey> Members { get; }

    ImmutableHashSet<IMistType> Types { get; }

    bool Suspends(MethodKey owner, Operation operation);

    bool Waits(MethodKey owner, LoweredFunction function, IMistType? type);
}