using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;
using Mist.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Staged.Data;

internal static partial class TypeClasses
{
    public static IMistType? Payload(IMistType type)
    {
        return OptionalUnion.InnerType(Unaliased(type));
    }

    public static IReadOnlyList<IMistType> Constituents(IMistType type)
    {
        return Unaliased(type) is UnionType union ? union.Constituents : [];
    }

    public static IMistType? Awaited(IMistType type)
    {
        return TaskResult.Of(TaskResult.Unaliased(Unaliased(type)));
    }

    public static bool Releases(IMistType type)
    {
        return Payload(type) is { } payload ? Releases(payload) : Awaited(type) is not null || OwesRelease(type);
    }

    private static (TypeClass Class, string? Refusal)? Deferred(IMistType type, CloneDerivation clones)
    {
        IEnumerable<IMistType> parts;
        if(type is FunctionType function)
        {
            parts = function.ParameterTypes.Append(function.ReturnType);
        }
        else if(Awaited(type) is { } awaited)
        {
            parts = [awaited];
        }
        else
        {
            return null;
        }

        foreach(var part in parts.Where(part => !OptionalUnion.IsVoid(Unaliased(part))))
        {
            if(Of(part, clones, owned: IsOwned(part, clones)).Refusal is { } refusal)
            {
                return (TypeClass.Unsupported, $"type: {(type is FunctionType ? "function" : "task")} over {refusal["type: ".Length..]}");
            }
        }

        return (TypeClass.Reference, null);
    }

    private static (TypeClass Class, string? Refusal) Composite(UnionType union, CloneDerivation clones)
    {
        var optional = OptionalUnion.IsOptional(union);
        var named = optional ? "optional" : "union";
        foreach(var constituent in union.Constituents)
        {
            var (found, refusal) = Of(constituent, clones, owned: optional && OwesRelease(constituent));
            if(refusal is not null)
            {
                return (TypeClass.Unsupported, $"type: {named} of {refusal["type: ".Length..]}");
            }

            if(found is TypeClass.Optional or TypeClass.Union)
            {
                return (TypeClass.Unsupported, $"type: {named} of a union");
            }
        }

        return (optional ? TypeClass.Optional : TypeClass.Union, null);
    }
}