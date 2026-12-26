using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal static partial class DropInsertion
{
    public static bool ReleasesInWith(IMistType type)
    {
        return ReleasesInstalled(type) || InheritsClrDisposal(type);
    }

    private static bool InheritsClrDisposal(IMistType type)
    {
        if(Definition(type) is not ClassType { IsSupplied: false, Assembly.HasMistSource: true, BaseType: not null } source)
        {
            return false;
        }

        for(var current = source; current is not null; current = current.BaseType is { } parent ? Definition(parent) as ClassType : null)
        {
            if(!current.Assembly.HasMistSource)
            {
                return current.Assembly.Kind == MistAssemblyKind.Ambient && current.IsDisposableDrop;
            }

            if(Declares(current) || current.MethodsList.Exists(method => method is
                { Name: "Dispose", ParametersList.Count: 0, TypeParametersList.Count: 0, Modifiers.IsStatic: false }))
            {
                return false;
            }
        }

        return false;
    }

    public static string ReleaseInstalled(string value, IMistType type, bool awaits)
    {
        if(!InheritsClrDisposal(type))
        {
            return Release(value, type, awaits);
        }

        var dispose = $"(({TypeNames.Of("System.IDisposable")}?){value})?.Dispose();";
        return ReleasesInstalled(type) ? $"try {{ {Release(value, type, awaits)} }} finally {{ {dispose} }}" : dispose;
    }
}