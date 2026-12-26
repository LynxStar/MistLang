namespace Mist.ProgramModel.Model.Types;

internal sealed class TuplePositionType(TupleType shape, int index)
    : TypeParameter(TupleType.PositionalName(index + 1), index, shape.Scope, null)
{
    public TupleType Shape { get; } = shape;

    public int Index { get; } = index;
}