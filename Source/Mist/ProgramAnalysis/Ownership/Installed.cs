namespace Mist.ProgramAnalysis.Ownership;

/// <summary>
/// The root of the place a <c>with</c> scope holds where the scope names no binding. No local stands for
/// that place, so the root itself carries the Tier the installed value is used at inside the scope
/// (ownership-v3 Requirement 20.1 and 20.8).
/// </summary>
internal sealed record Installed(object Scope, Holder Tier);