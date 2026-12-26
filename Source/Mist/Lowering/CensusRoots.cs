using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Lowering;

internal static class CensusRoots
{
    public static Method? RefusedEntry(MistAssembly project, StagedCensus census)
    {
        census.Refuse(project.Name, "", "User", "top-level statements or an unresolved entry point");
        return null;
    }

    public static List<CompilationUnit> Units(MistAssembly project, IEnumerable<MistAssembly> assemblies, StagedCensus census)
    {
        var units = new List<CompilationUnit>(project.CompilationUnits);
        units.AddRange(assemblies.Where(assembly => assembly.Kind == MistAssemblyKind.Reference).SelectMany(assembly => assembly.CompilationUnits));
        foreach(var extension in units.SelectMany(unit => unit.Extensions))
        {
            census.Refuse(extension.CarrierName, "", "User", "extension blocks");
        }

        return units;
    }

    public static bool UnsupportedSlot(Method method)
    {
        return method.Modifiers.IsStatic || method.TypeParametersList.Count > 0;
    }

    public static IEnumerable<MethodKey> Slots(IMistType type, AbstractType contract, StagedCensus census)
    {
        foreach(var method in contract.MethodsList)
        {
            var key = MethodKey.Plain(method);
            if(UnsupportedSlot(method))
            {
                census.Refuse(type.FullyQualifiedName, StagedCensus.MemberName(key), StagedCensus.Origin(type), "static or generic slot");
            }
            else
            {
                yield return key;
            }
        }

        foreach(var property in contract.PropertiesList.Where(property => property.Modifiers.IsStatic))
        {
            census.Refuse(type.FullyQualifiedName, property.Name, StagedCensus.Origin(type), "static or generic slot");
        }

        foreach(var key in MemberTable.Getters(type, contract.PropertiesList.Where(property => !property.Modifiers.IsStatic), census))
        {
            yield return key;
        }
    }

    public static IEnumerable<string> Obstacles(IMistType type, MemberType declaration)
    {
        if(declaration.TypeParametersList.Count > 0 && type is not ConstructedType)
        {
            yield return "open generic type";
        }

        if(declaration is ClassType { BaseType: { Assembly.Kind: not MistAssemblyKind.Ambient } })
        {
            yield return "class inheritance";
        }

        if(declaration is StructType { IsRef: true })
        {
            yield return "ref struct";
        }

        if(declaration is ConcreteType { IsOwned: true } && !TypeClasses.FlatCopy(type))
        {
            yield return "owned type";
        }

        if(declaration is AbstractType { OperatorsList.Count: > 0 })
        {
            yield return "abstract operator";
        }

        if(declaration.IndexersList.Exists(indexer => !MemberBody.Supports(indexer)))
        {
            yield return "indexer";
        }

        if(declaration.CastOperatorsList.Exists(op => op.Body is null || !op.Modifiers.IsStatic))
        {
            yield return "declared operator";
        }

        if(declaration.NestedTypes.Count > 0)
        {
            yield return "nested type";
        }
    }
}