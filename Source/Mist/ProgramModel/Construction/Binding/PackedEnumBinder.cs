using System.Numerics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal static class PackedEnumBinder
{
    internal const int MostFlags = 1 << 27;

    public static void Bind(EnumType type, BuilderContext context)
    {
        PackedEnumAllocation.Bind(new Site(type, context), MostFlags);
    }

    private sealed class Site(EnumType type, BuilderContext context) : IPackedEnumSite
    {
        public int DeclarationCount => type.DeclarationNode?.Members is { } members ? members.EnumMembers.Length + 1 : 0;
        public int MemberCount => type.MembersList.Count;
        public int? BackingWidth => type.HasFlagBacking ? BitwiseOperators.Width(type.UnderlyingType!) : null;
        public BigInteger? Length => type.Packing!.Length;
        public bool Signed => type.UnderlyingType!.FullyQualifiedName is "Standard.SByte" or "Standard.Int16" or "Standard.Int32" or "Standard.Int64";

        public EnumMemberNode Node(int index)
        {
            var members = type.DeclarationNode!.Members!;
            return index == 0 ? members.EnumMember : members.EnumMembers[index - 1];
        }

        public string Name(int index)
        {
            return Node(index).Name.Lexeme;
        }

        public bool Explicit(int index)
        {
            return Node(index).Value is not null;
        }

        public bool Defaulted(int index)
        {
            return Node(index).IsDefault is not null;
        }

        public BigInteger Skip(int index)
        {
            return Node(index).Count is { } count ? PackedRegionBuilder.Count(count) ?? 0 : BigInteger.One;
        }

        public IPackedFormulas Start()
        {
            return new Formulas(this, type.PackedSource?.DeclarationNode?.Name.Lexeme ?? type.Name);
        }

        public IPackedFormula Number(BigInteger bits)
        {
            return PackedFlagFormula.Number(bits);
        }

        public BigInteger Union(BigInteger left, BigInteger right)
        {
            return left | right;
        }

        public BigInteger Intersection(BigInteger left, BigInteger right)
        {
            return left & right;
        }

        public BigInteger Bit(int index)
        {
            return BigInteger.One << index;
        }

        public BigInteger Range(int start, int count)
        {
            return (Bit(count) - 1) << start;
        }

        public int Narrow(BigInteger number)
        {
            return (int)number;
        }

        public string MemberName(int index)
        {
            return type.MembersList[index].Name;
        }

        public bool HasValue(int index)
        {
            return type.MembersList[index].DeclarationNode?.Value is not null;
        }

        public void Cycle(int index)
        {
            type.FlagAllocationError = index < 0 ? type.DeclarationNode : type.MembersList[index].DeclarationNode;
        }

        public void Layout(BigInteger owned, BigInteger skipped, BigInteger width, int storage, int limitIndex)
        {
            type.FlagLimitError = limitIndex < 0 ? null : Node(limitIndex);
            type.OwnedFlags = owned;
            type.SkippedFlags = skipped;
            type.FlagWidth = width;
            type.UnderlyingType ??= context.Resolver.LookupWellKnown(storage switch
            {
                8 => WellKnownTypes.Byte,
                16 => WellKnownTypes.UInt16,
                32 => WellKnownTypes.UInt32,
                64 => WellKnownTypes.UInt64,
                _ => throw new ArgumentOutOfRangeException(nameof(storage)),
            });
        }

        public void Clear(int index)
        {
            type.MembersList[index].Value = null;
        }

        public void Limit(int index)
        {
            type.FlagLimitError ??= type.MembersList[index].DeclarationNode;
        }

        public void Assign(int index, BigInteger bits, BigInteger? integral)
        {
            var member = type.MembersList[index];
            var backing = type.UnderlyingType!;
            member.FlagBits = bits;
            var value = integral is { } number ? IntegralConstant.Box((Int128)number, backing) ?? bits : bits;
            member.Value = new LiteralExpression(member.DeclarationNode!, value, backing);
        }
    }

    private sealed class Formulas(Site site, string owner) : IPackedFormulas
    {
        private readonly Dictionary<string, PackedFlagFormula> earlier = new(StringComparer.Ordinal);

        public IPackedFormula? Read(int index)
        {
            return PackedEnumConstants.Read(site.Node(index).Value!, owner, earlier, MostFlags);
        }

        public IPackedFormula? Find(string name)
        {
            return earlier.GetValueOrDefault(name);
        }

        public void Remember(int index, IPackedFormula formula)
        {
            earlier[site.Name(index)] = (PackedFlagFormula)formula;
        }
    }
}