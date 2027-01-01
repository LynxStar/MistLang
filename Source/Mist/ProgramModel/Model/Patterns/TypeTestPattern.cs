using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Model.Patterns;

/// <summary>
/// A test that the scrutinee holds a named type, optionally binding it: <c>int i</c>, <c>int _</c>
/// and a bare <c>int</c> are all this one kind, differing only in whether a binding survives.
/// </summary>
internal sealed class TypeTestPattern(
    SyntaxNode node,
    IMistType testedType,
    LocalVariable? binding,
    IMistType? constituent = null,
    Pattern? refinement = null) : Pattern(node)
{
    /// <summary>
    /// The predicate a REFINED tested type narrows by, or null where the tested type carries no refinement or
    /// a predicate in its chain did not bind. Held here rather than read from the type so that its nodes are
    /// this test's own; see <see cref="Construction.Binding.Expressions.PatternBinder.PredicateOfTest"/>.
    /// </summary>
    public Pattern? Refinement { get; } = refinement;

    /// <summary>
    /// Which constituent of a union-typed scrutinee the test goes through, or the tested union itself for a
    /// result's payload. Null where the scrutinee is no union or is an optional. Resolved here rather than left
    /// to emission because the SAME lookup decides whether the test can match at all: a type no constituent
    /// can hold is reported.
    /// </summary>
    public IMistType? Constituent { get; } = constituent;

    public UnionType? UnionInput { get; init; }

    /// <summary>
    /// Whether this is <c>void</c> tested against an OPTIONAL, which asks whether the value is absent rather
    /// than whether it holds the unit value -- the reading <see cref="Expressions.VoidReading.Absence"/>
    /// gives the literal there. Decided by the binder, since this node does not keep an optional
    /// scrutinee's type.
    /// </summary>
    public bool TestsAbsence { get; init; }

    public IMistType ScrutineeType { get; init; } = UnknownType.Instance;
    public IReadOnlyList<SlotCapture> Captures { get; init; } = [];

    public IReadOnlyList<ITupleType> TupleSlotConstituents { get; init; } = [];

    public bool MovesScrutinee { get; init; }

    public override IMistType NarrowedType { get; } = testedType;

    public override LocalVariable? Binding { get; } = binding;
}