using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal static partial class DropInsertion
{
    private const string DisposeInWith = "ǀDisposeInWith";

    public static bool ReleasesInWith(IMistType type)
    {
        return ReleasesInstalled(type) || DisposesInWith(type);
    }

    private static bool DisposesInWith(IMistType type)
    {
        type = TypeNameEmitter.Closed(type);
        return UnionMembers.Union(type) is { } union
            ? union.Constituents.Any(DisposesInWith)
            : Definition(type) is ClassType source && InheritsClrDisposal(source);
    }

    private static bool InheritsClrDisposal(ClassType source)
    {
        for(var current = source; current is { IsSupplied: false, Assembly.HasMistSource: true, BaseType: { } parent };)
        {
            if(DeclaresManualCleanup(current))
            {
                return false;
            }

            if(Definition(parent) is not ClassType baseType)
            {
                return false;
            }

            if(baseType.Assembly.Kind == MistAssemblyKind.Ambient)
            {
                return baseType.IsDisposableDrop;
            }

            current = baseType;
        }

        return false;
    }

    private static bool DeclaresManualCleanup(ClassType type)
    {
        return Declares(type) || type.MethodsList.Exists(method => method is
        { Name: "Dispose", ParametersList.Count: 0, TypeParametersList.Count: 0, Modifiers.IsStatic: false });
    }

    public static string? WithDisposalMember(ClassType type)
    {
        if(type is not { IsSupplied: false, Assembly.HasMistSource: true, BaseType: { } parent }
            || Definition(parent) is not ClassType baseType)
        {
            return null;
        }

        // A subclass can replace inherited CLR disposal without changing its ordinary Drop dispatch.
        if(baseType.Assembly.HasMistSource)
        {
            return DeclaresManualCleanup(type) && InheritsClrDisposal(baseType) ? $"internal override void {DisposeInWith}() {{ }}" : null;
        }

        if(baseType.Assembly.Kind != MistAssemblyKind.Ambient || !baseType.IsDisposableDrop || DeclaresManualCleanup(type))
        {
            return null;
        }

        var modifier = type.IsSealed ? "" : "virtual ";
        return $"internal {modifier}void {DisposeInWith}() => (({TypeNames.Of("System.IDisposable")})this).Dispose();";
    }

    public static string ReleaseInstalled(string value, IMistType type, bool awaits)
    {
        if(!DisposesInWith(type) || InheritedDisposal(value, type) is not { } dispose)
        {
            return Release(value, type, awaits);
        }

        return ReleasesInstalled(type) ? $"try {{ {Release(value, type, awaits)} }} finally {{ {dispose} }}" : dispose;
    }

    private static string? InheritedDisposal(string value, IMistType type)
    {
        type = TypeNameEmitter.Closed(type);
        if(Optional(type) is { } optional)
        {
            return InheritedDisposal(value, optional);
        }

        if(UnionMembers.Union(type) is { } union)
        {
            var releases = UnionStorage.Members(union).Select(entry =>
            {
                var member = entry.Member;
                var accessor = $"As{UnionCarrierNames.ConstituentName(member, union)}";
                return InheritedDisposal($"{value}.{accessor}", member) is { } release
                    ? $"if ({value}.{UnionCarrierNames.TagTest(member, union)}) {{ {release} }}"
                    : null;
            }).OfType<string>().ToList();

            return releases.Count > 0 ? string.Join(" ", releases) : null;
        }

        return Definition(type) is ClassType source && InheritsClrDisposal(source) ? $"{value}?.{DisposeInWith}();" : null;
    }
}