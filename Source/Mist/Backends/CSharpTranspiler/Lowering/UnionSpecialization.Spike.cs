using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal sealed partial class UnionSpecialization
{
    private static readonly bool specializeAll = Environment.GetEnvironmentVariable("MIST_SPIKE_SPECIALIZE_ALL") == "1";

    private static void SeedSourceCopies(ProgramModelClass model, HashSet<MemberType> declarations, HashSet<Method> members)
    {
        foreach(var type in EmittedSources.Types(model).OfType<MemberType>().Where(TypeEmitter.ProducesDeclaration))
        {
            if(type.TypeParametersList.Exists(parameter => !SlotRoutes.IsValueRouted(parameter)))
            {
                _ = declarations.Add(type);
            }

            members.UnionWith(type.MethodsList.Where(method => method.TypeParametersList.Exists(parameter => !SlotRoutes.IsValueRouted(parameter))));
        }

        foreach(var block in SourceTypes.ExtensionsOf(model))
        {
            members.UnionWith(block.MethodsList.Where(method => method.TypeParametersList.Exists(parameter => !SlotRoutes.IsValueRouted(parameter))));
        }
    }
}