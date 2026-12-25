using System.Runtime.CompilerServices;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

internal sealed class EnumDemandGroups(Func<EnumType, bool> isConstant)
{
    private readonly ConditionalWeakTable<EnumType, HashSet<EnumMember>> leftUnset = [];

    public EnumMemberDemand? Of(EnumType type, IReadOnlySet<MemberAccessExpression> inlined)
    {
        return EnumMemberDemand.Of(type, inlined, isConstant);
    }

    public bool MayBeLeftUnset(EnumType type, EnumMember member)
    {
        return leftUnset.GetValue(type, declared => Of(declared, EnumMemberInlining.Of(declared))?.Waits?.Unfinished(declared) ?? []).Contains(member);
    }
}