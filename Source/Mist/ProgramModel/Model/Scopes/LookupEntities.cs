using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Model.Scopes;

/// <summary>
/// Reads the entities of a lookup result as the C# classes that implement their contracts. It goes when those
/// classes are Mist's and a result can name them itself.
/// </summary>
internal static class LookupEntities
{
    extension(TypeResult result)
    {
        public IReadOnlyList<ConstructedType>? BaseConstructions => result.Path is null ? null : Constructions(result.Path);

        public TypeParameter? Slot => (TypeParameter?)result.ClosedParameter;
    }

    extension(FieldResult result)
    {
        public Field Field => (Field)result.Declared;

        public IReadOnlyList<ConstructedType> BaseConstructions => Constructions(result.Path);

        public (TupleType Shape, int Index)? TuplePosition => result.TupleShape is TupleType shape ? (shape, result.TupleIndex) : null;
    }

    extension(PropertyResult result)
    {
        public Property Property => (Property)result.Declared;

        public IReadOnlyList<ConstructedType> BaseConstructions => Constructions(result.Path);
    }

    private static IReadOnlyList<ConstructedType> Constructions(IReadOnlyList<IConstructedType> path)
    {
        return path.Count == 0 ? [] : path as IReadOnlyList<ConstructedType> ?? [.. path.Cast<ConstructedType>()];
    }
}