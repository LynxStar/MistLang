using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

internal static class SourceAttributes
{
    public static IEnumerable<DeclaredAttribute> Of(IEnumerable<MistType> types, IEnumerable<ExtensionBlock> extensions)
    {
        return WithTargets(types, extensions).Select(pair => pair.Attribute);
    }

    public static IEnumerable<(DeclaredAttribute Attribute, bool OnEnum)> WithTargets(IEnumerable<MistType> types, IEnumerable<ExtensionBlock> extensions)
    {
        foreach(var type in types)
        {
            foreach(var attribute in type switch
            {
                MemberType member => member.DeclaredAttributesList,
                EnumType enumeration => enumeration.DeclaredAttributesList,
                _ => Enumerable.Empty<DeclaredAttribute>(),
            })
            {
                yield return (attribute, type is EnumType);
            }

            if(type is MemberType owner)
            {
                foreach(var attribute in (owner is ConcreteType concrete ? concrete.FieldsList : Enumerable.Empty<Field>()).SelectMany(field => field.DeclaredAttributesList)
                    .Concat(owner.PropertiesList.SelectMany(property => property.DeclaredAttributesList))
                    .Concat(owner.IndexersList.SelectMany(indexer => indexer.DeclaredAttributesList.Concat(indexer.ParametersList.SelectMany(parameter => parameter.DeclaredAttributesList))))
                    .Concat(Methods(owner.EnumerateDelegates())))
                {
                    yield return (attribute, false);
                }
            }
        }

        foreach(var block in extensions)
        {
            foreach(var attribute in Methods(block.MethodsList).Concat(block.PropertiesList.SelectMany(property => property.DeclaredAttributesList)))
            {
                yield return (attribute, false);
            }
        }
    }

    private static IEnumerable<DeclaredAttribute> Methods(IEnumerable<Method> methods)
    {
        return methods.SelectMany(method => method.DeclaredAttributesList.Concat(method.ParametersList.SelectMany(parameter => parameter.DeclaredAttributesList)));
    }
}