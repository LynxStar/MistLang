using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel;

internal static class FlagPatterns
{
    public static bool Contains(ComparisonPattern pattern)
    {
        return pattern is { IsExactEquality: false, Kind: ComparisonKind.Equal, Bound: MemberAccessExpression { Member: EnumMemberResult member } }
            && EnumClosings.Declared(member.DeclaringType) is { IsFlags: true };
    }

    public static EnumType? Type(IMistType type)
    {
        return EnumClosings.Declared(PackedStorage.Unwrap(type)) is { IsFlags: true } flags ? flags : null;
    }
}