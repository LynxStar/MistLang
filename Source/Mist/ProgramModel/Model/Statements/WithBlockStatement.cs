using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Storm.Runtime;

namespace Mist.ProgramModel.Model.Statements;

/// <summary>
/// A context scope: <c>with(expr) { body }</c>, which makes a value ambient for the block and drops
/// it on the way out.
/// <para>
/// The value is evaluated ONCE, before the block, and the same instance is both pushed and dropped.
/// Holding it as an expression rather than a local is what keeps that a fact about the model: how
/// the single evaluation is achieved is the target's problem, and C# needs a temporary for it where
/// another backend might not.
/// </para>
/// </summary>
internal sealed class WithBlockStatement(
    Expression value, Block body, LocalVariable? binding = null, IMistType? keyType = null)
    : Statement
{
    public Expression Value { get; } = value;

    public Block Body { get; } = body;

    public SyntaxNode? DeclarationNode { get; init; }

    public IReadOnlyList<SlotCapture> Captures { get; init; } = [];

    /// <summary>
    /// The type the value is made ambient UNDER, which is the declared one where a form names it and
    /// the value's own otherwise. The two are not the same question: a written type is how the author
    /// controls variance -- <c>with Shape _ = new Circle(...)</c> offers a Shape -- and reading the
    /// value's type instead would file it under Circle where nothing looks for it.
    /// </summary>
    public IMistType KeyType { get; } = keyType ?? value.Type;

    /// <summary>
    /// Null for <c>with(expr)</c>, which names no value.
    /// </summary>
    public LocalVariable? Binding { get; } = binding;
}