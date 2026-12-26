using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal sealed partial class UnionSpecialization
{
    internal static bool SpecializeAll { get; } = Environment.GetEnvironmentVariable("MIST_SPIKE_SPECIALIZE_ALL") == "1";

    internal static ILookup<Method, IReadOnlyList<IMistType>> ReportCalls(ProgramModelClass model)
    {
        return Calls(model, [.. active!.methods.Keys])
            .ToLookup(call => call.Method.SourceDeclaration ?? call.Method, call => (IReadOnlyList<IMistType>)[.. call.BlockArguments, .. call.Arguments]);
    }

    private static void SeedSourceCopies(ProgramModelClass model, HashSet<MemberType> declarations, HashSet<Method> members)
    {
        var roots = EmittedSources.Bodies(model).Select(root => root.Root).ToList();
        var routed = SlotSensitivity.Closings(model, roots)
            .Where(closing => closing.Arguments.Any(SlotSensitivity.MentionsRouted))
            .Select(closing => closing.Definition is Method method ? method.SourceDeclaration ?? method : closing.Definition)
            .ToHashSet();

        bool canCopy(IHasTypeParameters declaration)
        {
            return !routed.Contains(declaration) && declaration.TypeParametersList.Any(parameter => !SlotRoutes.IsValueRouted(parameter));
        }

        foreach(var type in EmittedSources.Types(model).OfType<MemberType>().Where(TypeEmitter.ProducesDeclaration))
        {
            if(canCopy(type))
            {
                _ = declarations.Add(type);
            }

            members.UnionWith(type.MethodsList.Where(canCopy));
        }

        foreach(var block in SourceTypes.ExtensionsOf(model))
        {
            members.UnionWith(block.MethodsList.Where(canCopy));
        }
    }
}