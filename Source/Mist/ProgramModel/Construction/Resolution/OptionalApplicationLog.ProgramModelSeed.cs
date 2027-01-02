using Mist.ProgramModel.Contracts.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Resolution;

internal sealed class OptionalApplication(IMistType inner, SyntaxNode node, IApplicationScope? writtenIn)
{
    public IMistType Inner { get; } = inner;

    public SyntaxNode Node { get; } = node;

    public IApplicationScope? WrittenIn { get; } = writtenIn;
}

internal sealed class OptionalApplicationLog
{
    private readonly List<OptionalApplication> applications = [];

    public IReadOnlyList<OptionalApplication> Applications => applications;

    public void Absorb(OptionalApplicationLog attempted)
    {
        applications.AddRange(attempted.applications);
    }

    public void Record(IMistType inner, SyntaxNode node, IApplicationScope? writtenIn)
    {
        applications.Add(new OptionalApplication(inner, node, writtenIn));
    }
}