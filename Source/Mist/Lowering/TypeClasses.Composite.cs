using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.Lowering;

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

    /// <summary>
    /// An optional or a union is classed when everything it may hold is an ordinary value nobody has to release. The
    /// refusal names what it holds that is not, so the ranking shows what stands behind the optional.
    /// </summary>
    private static (TypeClass Class, string? Refusal) Composite(UnionType union, CloneDerivation clones, Func<ConstructedType, bool>? copied)
    {
        var optional = OptionalUnion.IsOptional(union);
        var named = optional ? "optional" : "union";
        foreach(var constituent in union.Constituents)
        {
            var (found, refusal) = Of(constituent, clones, owned: false, copied);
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