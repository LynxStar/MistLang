using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Model.Patterns;

/// <summary>
/// <c>(p, q, ...)</c>. Each element pattern matches against the element the scrutinee holds at that
/// position, so an element's type is its subpattern's scrutinee and nesting narrows progressively.
/// </summary>
internal sealed class TuplePattern(
    SyntaxNode node,
    IReadOnlyList<Pattern> elements,
    IMistType narrowedType,
    IMistType? testedType,
    LocalVariable? binding) : Pattern(node)
{
    public IReadOnlyList<Pattern> Elements { get; } = elements;

    /// <summary>
    /// The tuple type matching must establish at RUNTIME, or null where the scrutinee already is a
    /// tuple and the pattern only reads its elements out. The two emit differently: a scrutinee that is
    /// not a tuple has to name the ValueTuple first, because C# reads a bare positional pattern as a
    /// deconstruction of whatever it was given.
    /// </summary>
    public IMistType? TestedType { get; } = testedType;

    /// <summary>
    /// Whether an element is left <c>unknown</c>, so no one tuple type is what matching establishes and the
    /// scrutinee is asked for its length and for each element on its own.
    /// </summary>
    public bool MatchesByElement => TestedType is not null && NarrowedType is UnknownType;

    /// <summary>
    /// The pack whose width matching tests, where the scrutinee is a pack of open width
    /// (<c>args is (int a, int b)</c> over <c>params TArgs args</c>). Each element then matches the
    /// pack's element at its index, and the pattern matches only where the pack holds exactly as many
    /// -- a fact each specialization knows and the body it is written in does not.
    /// </summary>
    public TypeParameter? OpenPack { get; init; }

    public UnionType? CorrelatedInput { get; init; }

    public IMistType? Constituent { get; init; }

    public bool MovesScrutinee { get; init; }

    public override IMistType NarrowedType { get; } = narrowedType;

    public override LocalVariable? Binding { get; } = binding;
}