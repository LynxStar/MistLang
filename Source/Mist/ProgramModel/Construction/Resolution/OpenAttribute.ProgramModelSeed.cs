using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Resolution;

internal interface IAttributeSite
{
    bool InAttribute { get; }

    bool Lifted(IMistType subject);

    bool Error(IMistType subject);

    IEnumerable<ITypeParameter> Occurrences(IMistType subject);

    ITypeParameter? Projected(PropertyResult property);

    IMistType Apply(ITypeParameter parameter);
}

internal static class OpenAttribute
{
    public static bool Slot(TypeResult found, IAttributeSite site, ITypeReading reading)
    {
        return AttributeLookup.IsDependentValue(found, reading) && !site.Lifted(found.Type)
            && !site.Error(found.Type) && !found.IsFailed && site.InAttribute;
    }

    public static ITypeParameter? InType(IMistType subject, IAttributeSite site, ITypeReading reading)
    {
        if(site.InAttribute)
        {
            foreach(var parameter in site.Occurrences(subject))
            {
                if(reading.IsDependent(parameter) && reading.PackKindOf(parameter) == TypePackKind.None)
                {
                    return parameter;
                }
            }
        }

        return null;
    }

    public static ITypeParameter? Projection(LookupResult found, IAttributeSite site, ITypeReading reading)
    {
        if(found is PropertyResult property && site.Projected(property) is ITypeParameter parameter && site.InAttribute)
        {
            return InType(site.Apply(parameter), site, reading);
        }

        return null;
    }
}