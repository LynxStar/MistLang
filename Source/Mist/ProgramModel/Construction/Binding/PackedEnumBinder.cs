using System.Numerics;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal static class PackedEnumBinder
{
    public static void Bind(EnumType type, BuilderContext context)
    {
        var earlier = new Dictionary<string, PackedFlagFormula>(StringComparer.Ordinal);
        var written = new List<PackedFlagFormula>();
        var limit = type.FlagLimit.Bits;
        var next = 0;
        var reached = BigInteger.Zero;
        var skipped = BigInteger.Zero;
        var members = type.DeclarationNode?.Members;
        foreach(var node in members is null ? [] : members.EnumMembers.Prepend(members.EnumMember))
        {
            if(node.Name.Lexeme == "_")
            {
                var count = node.Count is null ? BigInteger.One : PackedRegionBuilder.Count(node.Count) ?? 0;
                if(count + next > limit)
                {
                    type.FlagLimitError = node;
                    break;
                }

                if(count > 0)
                {
                    skipped |= ((BigInteger.One << (int)count) - 1) << next;
                    next += (int)count;
                }

                continue;
            }

            if(node.Value is null && node.IsDefault is null && next >= limit)
            {
                type.FlagLimitError = node;
                break;
            }

            var formula = node.Value is { } value
                ? PackedEnumConstants.Read(value, type.PackedSource?.DeclarationNode?.Name.Lexeme ?? type.Name, earlier, limit)
                : PackedFlagFormula.Number(node.IsDefault is not null ? BigInteger.Zero : BigInteger.One << next);
            if(formula is null)
            {
                continue;
            }

            var used = formula.Used(reached);
            next = Math.Max(next, (int)formula.Turned(reached | used, used).GetBitLength());
            reached |= formula.Numbers(reached);
            earlier[node.Name.Lexeme] = formula;
            written.Add(formula);
        }

        var owned = Owned(written, reached);
        type.OwnedFlags = owned;
        type.SkippedFlags = skipped;
        type.FlagWidth = type.HasFlagBacking ? BitwiseOperators.Width(type.UnderlyingType!) : type.Packing!.Length * 8 ?? Math.Max(1, next);
        type.UnderlyingType ??= context.Resolver.LookupWellKnown(Storage(type.FlagWidth));
        foreach(var member in type.MembersList)
        {
            if(!earlier.TryGetValue(member.Name, out var formula))
            {
                member.Value = null;
                continue;
            }

            if(formula.At(owned) is not { } bits)
            {
                type.FlagLimitError ??= member.DeclarationNode;
                break;
            }

            member.FlagBits = bits;
            object value = bits;
            if(type.FlagWidth > 0 && type.FlagWidth <= 64 && bits >= 0 && bits.GetBitLength() <= type.FlagWidth)
            {
                var signed = type.UnderlyingType.FullyQualifiedName is "Standard.SByte" or "Standard.Int16" or "Standard.Int32" or "Standard.Int64";
                var number = signed && bits >= (BigInteger.One << ((int)type.FlagWidth - 1)) ? bits - (BigInteger.One << (int)type.FlagWidth) : bits;
                value = IntegralConstant.Box((Int128)number, type.UnderlyingType) ?? value;
            }

            member.Value = new LiteralExpression(member.DeclarationNode!, value, type.UnderlyingType);
        }
    }

    /// <summary>
    /// The largest set in which each flag is turned on by a member whose own numbers name it. Starting from no flags
    /// instead would lose a number masked with a complement, which is on only once the enum owns its bits.
    /// </summary>
    private static BigInteger Owned(List<PackedFlagFormula> written, BigInteger reached)
    {
        var owned = reached;
        do
        {
            reached = owned;
            owned = written.Aggregate(reached, (all, formula) => all | formula.Numbers(reached));
        }
        while(owned != reached);

        do
        {
            reached = owned;
            owned = reached & written.Aggregate(BigInteger.Zero, (all, formula) => all | formula.Turned(reached, formula.Numbers(reached)));
        }
        while(owned != reached);

        return owned;
    }

    private static WellKnownType Storage(BigInteger bits)
    {
        return bits <= 8 ? WellKnownTypes.Byte : bits <= 16 ? WellKnownTypes.UInt16 : bits <= 32 ? WellKnownTypes.UInt32 : WellKnownTypes.UInt64;
    }
}