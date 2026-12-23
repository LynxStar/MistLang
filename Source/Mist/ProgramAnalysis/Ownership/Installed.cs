namespace Mist.ProgramAnalysis.Ownership;

/// <summary>
/// The root of a place held in context with no local to stand for it, so the root itself carries the Tier:
/// <see cref="Scope"/> is a <c>with</c> block that names no binding, or the context type of a read that no scope
/// of the body installs (ownership-v3 Requirements 20.1 and 20.8).
/// </summary>
internal sealed record Installed(object Scope, Holder Tier);