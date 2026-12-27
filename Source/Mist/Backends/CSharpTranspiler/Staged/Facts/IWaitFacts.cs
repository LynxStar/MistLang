using System.Collections.Immutable;
using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;

namespace Mist.Backends.CSharpTranspiler.Staged.Facts;

internal interface IWaitFacts
{
    ImmutableHashSet<MethodKey> Members { get; }

    ImmutableHashSet<IMistType> Types { get; }

    bool Suspends(Operation operation);

    bool Waits(LoweredFunction function, IMistType? type);
}