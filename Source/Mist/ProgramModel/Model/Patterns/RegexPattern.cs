using Mist.ProgramModel.Contracts.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Model.Patterns;

/// <summary>
/// A pattern that matches when the scrutinee matches a regex, in FULL: <c>s is `^[a-z]+$`</c>.
/// </summary>
internal sealed class RegexPattern(SyntaxNode node, IMistType scrutineeType, string pattern)
    : Pattern(node)
{
    /// <summary>
    /// The pattern as a string literal's body, the form
    /// <see cref="Expressions.RegexLiteralExpression.Pattern"/> holds. Full-match anchoring is the
    /// BACKEND's and is not recorded here: how a partial-match engine is asked a full-match question
    /// is a fact about that engine.
    /// </summary>
    public string Pattern { get; } = pattern;

    public override IMistType NarrowedType { get; } = scrutineeType;

    public override LocalVariable? Binding => null;
}