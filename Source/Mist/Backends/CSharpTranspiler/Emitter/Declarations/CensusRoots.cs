using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Backends.CSharpTranspiler.Emitter.Facts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter.Declarations;

internal static class CensusRoots
{
    public static Method? RefusedEntry(MistAssembly project, EmitterCensus census)
    {
        census.Refuse(project.Name, "", "User", "top-level statements or an unresolved entry point");
        return null;
    }

    public static List<CompilationUnit> Units(MistAssembly project, IEnumerable<MistAssembly> assemblies)
    {
        var units = new List<CompilationUnit>(project.CompilationUnits);
        units.AddRange(assemblies.Where(assembly => assembly.Kind == MistAssemblyKind.Reference).SelectMany(assembly => assembly.CompilationUnits));
        return units;
    }

    public static IEnumerable<MethodKey> Slots(IMistType type, AbstractType contract, EmitterCensus? census, IMistType? unit)
    {
        if(type is ConstructedType closed)
        {
            foreach(var slot in ProgramFacts.StoredSlots(contract, closed))
            {
                yield return MemberBody.ValueSlot(slot, type);
            }
        }

        foreach(var method in contract.MethodsList.Where(method => !method.Modifiers.IsStatic && method.TypeParametersList.Count == 0))
        {
            yield return new MethodKey(method, type, []);
        }

        foreach(var key in MemberTable.Accessors(type, contract, census, unit))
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

        if(declaration is AbstractType { OperatorsList.Count: > 0 })
        {
            yield return "abstract operator";
        }

        if(declaration.IndexersList.Exists(indexer => !MemberBody.Supports(indexer)))
        {
            yield return "indexer";
        }

        if(declaration.CastOperatorsList.Exists(op => (op.Body is null && !op.CopiesClone) || !op.Modifiers.IsStatic))
        {
            yield return "declared operator";
        }
    }
}