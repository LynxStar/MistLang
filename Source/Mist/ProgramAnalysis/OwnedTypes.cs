using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

internal static class OwnedTypes
{
    public static SubstructuralDiscipline Substructural(IMistType type)
    {
        return ResultTransfers.Discipline(type);
    }

    public static bool IsValue(IMistType type)
    {
        return type is StructType or ConstructedType { Definition: StructType };
    }
}