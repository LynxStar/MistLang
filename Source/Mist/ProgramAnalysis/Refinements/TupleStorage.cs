using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Refinements;

internal static class TupleStorage
{
    public static IReadOnlyList<Field> PositionalFields(IMistType type)
    {
        return Requirement.Unrefined(type) switch
        {
            TupleType tuple => tuple.PositionalFields,
            NamedTupleType named => named.Underlying.PositionalFields,
            _ => [],
        };
    }

    public static Field PositionalField(IMistType receiver, Field field)
    {
        if(Requirement.Unrefined(receiver) is NamedTupleType named && named.Fields.Contains(field) && !named.Underlying.PositionalFields.Contains(field))
        {
            for(var i = 0; i < named.ElementNames.Count; i++)
            {
                if(named.ElementNames[i] == field.Name)
                {
                    return named.Underlying.PositionalFields[i];
                }
            }
        }

        return field;
    }
}