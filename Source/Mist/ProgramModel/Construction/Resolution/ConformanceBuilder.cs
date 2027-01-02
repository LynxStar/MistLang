namespace Mist.ProgramModel.Construction.Resolution;

/// <summary>
/// Phase 2c builder for retroactive conformance (with blocks), run after types and extensions are
/// resolved.
/// </summary>
internal sealed class ConformanceBuilder(BuilderContext context, ScopeResolver scopeResolver)
{
    public void BuildAll()
    {
        foreach(var pending in context.PendingConformances)
        {
            new ConformanceMapping(pending.Declaration, new ConformanceEntities(context, scopeResolver, pending)).Build();
        }
    }
}