using System.Numerics;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Binding;

internal static class PackedEnumBinder
{
    internal const int MostFlags = 1 << 27;

    public static void Bind(EnumType type, BuilderContext context)
    {
        var allocation = Allocate(type, null);
        var owned = Owned(allocation.Written, allocation.Reached);
        var seen = new HashSet<BigInteger>();
        SyntaxNode? changing = null;
        while(seen.Add(owned))
        {
            var next = Allocate(type, owned);
            var nextOwned = Owned(next.Written, next.Reached);
            if(nextOwned == owned)
            {
                allocation = next;
                break;
            }

            changing ??= type.MembersList.FirstOrDefault(member => member.DeclarationNode?.Value is not null
                && allocation.Earlier.TryGetValue(member.Name, out var before) && next.Earlier.TryGetValue(member.Name, out var after)
                && before.At(owned) != after.At(nextOwned))?.DeclarationNode;
            allocation = next;
            owned = nextOwned;
            if(seen.Contains(owned))
            {
                type.FlagAllocationError = changing ?? type.DeclarationNode;
            }
        }

        type.FlagLimitError = allocation.LimitError;
        type.OwnedFlags = owned;
        type.SkippedFlags = allocation.Skipped;
        type.FlagWidth = type.HasFlagBacking ? BitwiseOperators.Width(type.UnderlyingType!)
            : type.Packing!.Length * 8 ?? Math.Max(Math.Max(1, allocation.Next), owned.GetBitLength());
        type.UnderlyingType ??= context.Resolver.LookupWellKnown(Storage(type.FlagWidth));
        foreach(var member in type.MembersList)
        {
            if(!allocation.Earlier.TryGetValue(member.Name, out var formula))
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

    private sealed record Allocation(
        Dictionary<string, PackedFlagFormula> Earlier,
        List<PackedFlagFormula> Written,
        BigInteger Reached,
        BigInteger Skipped,
        int Next,
        SyntaxNode? LimitError);

    private static Allocation Allocate(EnumType type, BigInteger? owned)
    {
        SyntaxNode? limitError = null;
        var earlier = new Dictionary<string, PackedFlagFormula>(StringComparer.Ordinal);
        var written = new List<PackedFlagFormula>();
        var next = 0;
        var reached = BigInteger.Zero;
        var skipped = BigInteger.Zero;
        var members = type.DeclarationNode?.Members;
        foreach(var node in members is null ? [] : members.EnumMembers.Prepend(members.EnumMember))
        {
            if(node.Name.Lexeme == "_")
            {
                var count = node.Count is null ? BigInteger.One : PackedRegionBuilder.Count(node.Count) ?? 0;
                if(count + next > MostFlags)
                {
                    limitError ??= node;
                    next = MostFlags;
                    continue;
                }

                if(count > 0)
                {
                    skipped |= ((BigInteger.One << (int)count) - 1) << next;
                    next += (int)count;
                }

                continue;
            }

            if(node.Value is null && node.IsDefault is null && next >= MostFlags)
            {
                limitError ??= node;
                continue;
            }

            var formula = node.Value is { } value
                ? PackedEnumConstants.Read(value, type.PackedSource?.DeclarationNode?.Name.Lexeme ?? type.Name, earlier, MostFlags)
                : PackedFlagFormula.Number(node.IsDefault is not null ? BigInteger.Zero : BigInteger.One << next);
            if(formula is null)
            {
                continue;
            }

            var used = formula.Used(owned ?? reached);
            next = Math.Max(next, (int)formula.Turned(owned ?? (reached | used), used).GetBitLength());
            reached |= formula.Numbers(owned ?? reached);
            earlier[node.Name.Lexeme] = formula;
            written.Add(formula);
        }

        return new Allocation(earlier, written, reached, skipped, next, limitError);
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