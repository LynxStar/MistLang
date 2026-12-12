using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal static class TaggedOptional
{
    public static string? VoidArm(IMistType type)
    {
        return UnknownUnions.Carrier(type) is { } union && union.Constituents.FirstOrDefault(OptionalUnion.IsVoid) is { } absent
            ? UnionCarrierNames.ConstituentName(absent, union)
            : null;
    }

    public static string AbsenceTest(IMistType type, string target)
    {
        return VoidArm(type) is { } tag ? $"{target}.Is{tag}" : $"{target} is null";
    }

    public static bool Narrows(LocalReferenceExpression local)
    {
        return local.IsNarrowed
            && VoidArm(local.Local.Type) is not null
            && TypeNameEmitter.Closed(local.Type) is UnionType union
            && !OptionalUnion.ContainsVoid(union);
    }
}