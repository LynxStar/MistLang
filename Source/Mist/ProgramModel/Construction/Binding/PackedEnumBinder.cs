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
        var next = 0;
        var owned = BigInteger.Zero;
        var skipped = BigInteger.Zero;
        var members = type.DeclarationNode?.Members;
        foreach(var node in members is null ? [] : members.EnumMembers.Prepend(members.EnumMember))
        {
            if(node.Name.Lexeme == "_")
            {
                var count = node.Count is null ? BigInteger.One : PackedRegionBuilder.Count(node.Count) ?? 0;
                if(count + next > PackedEnumCapacity.Bits)
                {
                    type.FlagCapacityError = node;
                    break;
                }

                if(count > 0 && count <= int.MaxValue - next)
                {
                    skipped |= ((BigInteger.One << (int)count) - 1) << next;
                    next += (int)count;
                }

                continue;
            }

            PackedFlagFormula? formula;
            try
            {
                formula = node.Value is { } written ? PackedEnumConstants.Read(written, type.PackedSource?.DeclarationNode?.Name.Lexeme ?? type.Name, earlier) : null;
            }
            catch(NotSupportedException capacity) when(capacity.Message == PackedEnumCapacity.Reason)
            {
                type.FlagCapacityError = node;
                break;
            }

            if(node.Value is null)
            {
                if(node.IsDefault is null && next >= PackedEnumCapacity.Bits)
                {
                    type.FlagCapacityError = node;
                    break;
                }

                var value = node.IsDefault is not null ? BigInteger.Zero : BigInteger.One << next++;
                formula = new PackedFlagFormula(_ => value, value);
            }

            if(formula is not null)
            {
                earlier[node.Name.Lexeme] = formula;
                owned |= formula.At(0);
                next = Math.Max(next, (int)formula.Used.GetBitLength());
            }
        }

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

            BigInteger bits;
            try
            {
                bits = formula.At(owned);
            }
            catch(NotSupportedException capacity) when(capacity.Message == PackedEnumCapacity.Reason)
            {
                type.FlagCapacityError = member.DeclarationNode;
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

    private static WellKnownType Storage(BigInteger bits)
    {
        return bits <= 8 ? WellKnownTypes.Byte : bits <= 16 ? WellKnownTypes.UInt16 : bits <= 32 ? WellKnownTypes.UInt32 : WellKnownTypes.UInt64;
    }
}