using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Storm.Runtime;

namespace Mist.ProgramModel.Model.Patterns;

/// <summary>
/// A comparison of the scrutinee against a constant. A constant pattern is the
/// <see cref="ComparisonKind.Equal"/> case rather than a kind of its own. <see cref="IsExactEquality"/>
/// marks a written <c>==</c>, which asks a flags enum for exactly these flags rather than at least them.
/// <para>
/// Narrows to the scrutinee's own type: a value test says nothing about which type holds it, and the
/// type-selection case -- picking a constituent out of a union -- belongs to type-test narrowing.
/// </para>
/// </summary>
internal sealed class ComparisonPattern(
    SyntaxNode node, IMistType scrutineeType, ComparisonKind kind, Expression bound) : Pattern(node)
{
    public ComparisonKind Kind { get; } = kind;

    public Expression Bound { get; } = bound;

    public bool IsExactEquality { get; init; }

    public override IMistType NarrowedType { get; } = scrutineeType;

    public override LocalVariable? Binding => null;
}

internal enum ComparisonKind
{
    Equal,
    LessThan,
    GreaterThan,
    LessThanOrEqual,
    GreaterThanOrEqual,
}