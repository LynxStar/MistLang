using Mist.Backends.CSharpTranspiler.AmbientProvider;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler;

internal static class ClrSpelling
{
    public static IReadOnlyCollection<string> MistNames => WellKnownTypeMap.Spellings.Keys;

    private static string MistName(IMistType definition)
    {
        return (definition is ClassType { IsTargetStored: true, ProjectionSource: { } source } ? source : definition).FullyQualifiedName;
    }

    public static string? MetadataName(IMistType definition)
    {
        return WellKnownTypeMap.Spellings.GetValueOrDefault(MistName(definition));
    }

    public static bool IsListed(MistType definition)
    {
        return WellKnownTypeMap.Spellings.ContainsKey(MistName(definition));
    }
}