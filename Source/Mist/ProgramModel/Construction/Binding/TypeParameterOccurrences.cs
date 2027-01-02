using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal static class TypeParameterOccurrences
{
    public static HashSet<TypeParameter> In(IMistType type)
    {
        var found = new HashSet<TypeParameter>(ReferenceEqualityComparer.Instance);
        Collect(type, found);
        return found;
    }

    public static bool Mentions(IMistType type, TypeParameter parameter)
    {
        return ParameterOccurrenceQuery.Mentions(type, parameter, TypeWalkAdapter.Search);
    }

    public static void Collect(IMistType type, ISet<TypeParameter> into)
    {
        ParameterOccurrenceQuery.Collect(type, parameter => _ = into.Add((TypeParameter)parameter), TypeWalkAdapter.Search);
    }

    public static bool BearsUnknown(IMistType type)
    {
        return ParameterOccurrenceQuery.BearsUnknown(type, TypeWalkAdapter.Search);
    }

    public static bool BearsCapture(IMistType type)
    {
        return BearsCapture(type, static _ => true);
    }

    public static bool BearsCapture(IMistType type, Func<SlotCapture, bool> sought)
    {
        return ParameterOccurrenceQuery.BearsCapture(type, TypeWalkAdapter.Search, capture => sought((SlotCapture)capture));
    }
}