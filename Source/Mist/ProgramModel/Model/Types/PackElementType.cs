namespace Mist.ProgramModel.Model.Types;

/// <summary>
/// One element of a pack at a known index, where the pack's ARITY is fixed but its element types
/// are not, such as <c>TShapes[0]</c> for a <c>Type[2]:TShapes</c> pack.
/// <para>
/// A type parameter, which is what carries the whole-pack constraint down to it: a
/// <c>where TShapes : IShape</c> holds of every element, so answering with the pack's own
/// constraints lets a member of <c>IShape</c> resolve on one element. Being a parameter rather than
/// the pack matters in the other direction too -- the pack is a <c>Type[]</c> and would answer for
/// <c>Length</c>, which one element must not.
/// </para>
/// </summary>
internal sealed class PackElementType : TypeParameter
{
    public PackElementType(TypeParameter pack, int index)
        : base($"{pack.Name}[{index}]", index, pack.Scope, pack.DeclaringType)
    {
        Pack = pack;
        Index = index;
    }

    public TypeParameter Pack { get; }

    public int Index { get; }

    public TupleType? Projection { get; init; }

    /// <summary>
    /// The pack's own list and not a copy of it: an element named in a signature is created before the
    /// declaration's <c>where</c> clauses are resolved, and a copy taken then would stay empty.
    /// </summary>
    public override List<TypeParameterConstraint> ConstraintsList => Pack.ConstraintsList;
}