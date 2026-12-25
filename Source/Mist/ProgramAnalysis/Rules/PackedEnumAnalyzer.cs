using System.Numerics;
using Mist.Common.Diagnostics;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramAnalysis.Rules;

internal sealed class PackedEnumAnalyzer : IProgramAnalyzer
{
    public string Id => "packed-enums";

    public void Analyze(AnalysisContext context)
    {
        foreach(var type in context.Types.OfType<EnumType>())
        {
            if(type.Packing is not { } packing)
            {
                foreach(var member in type.MembersList.Where(member => member.DeclarationNode?.Count is not null))
                {
                    report(member.DeclarationNode!.Count!, "A skip belongs in a packed enum or packed storage");
                }

                continue;
            }

            if(type.FlagCapacityError is { } capacity)
            {
                report(capacity, PackedEnumCapacity.Reason);
                continue;
            }

            if(DeclarationError(type) is { } error)
            {
                var at = type.HasFlagBacking && !IntegralConstant.IsIntegral(type.UnderlyingType!)
                    ? (SyntaxNode?)type.DeclarationNode?.Type : null;
                report(at ?? packing.LengthNode ?? packing.Node, error);
            }

            foreach(var member in type.MembersList)
            {
                if(MemberError(type, member) is { } reason)
                {
                    report(member.DeclarationNode!, reason);
                }
            }

            var members = type.DeclarationNode?.Members;
            foreach(var skip in members is null ? [] : members.EnumMembers.Prepend(members.EnumMember).Where(member => member.Name.Lexeme == "_"))
            {
                if(skip.IsDefault is not null || skip.Value is not null || (skip.Count is { } count && (PackedRegionBuilder.Count(count) is not { } bits || bits < 1)))
                {
                    report(skip, "A skip is '_' or '_ : N', with a whole number literal of at least 1 bits");
                }
            }
        }

        void report(SyntaxNode node, string reason)
        {
            context.Report(ProgramAnalysisDiagnostics.InvalidPackedStorage, node, [], new TextValue(reason));
        }
    }

    internal static string? DeclarationError(EnumType type)
    {
        var packing = type.Packing!;
        if(packing.Error is { } error)
        {
            return error;
        }

        if(type.HasFlagBacking && !IntegralConstant.IsIntegral(type.UnderlyingType!))
        {
            return "A packed enum's backing type must be a whole number type";
        }

        if(type.HasFlagBacking && packing.Length is not null)
        {
            return "Write a backing type or a length, rather than both";
        }

        if(packing.Length is { } reserved && reserved * 8 > PackedEnumCapacity.Bits)
        {
            return PackedEnumCapacity.Reason;
        }

        if(packing.Length is { } length)
        {
            var backing = length == 1 ? "byte" : length == 2 ? "ushort" : length == 4 ? "uint" : length == 8 ? "ulong" : null;
            if(backing is not null)
            {
                return $"Use the backing type '{backing}' instead of packed({length})";
            }

            if(length > int.MaxValue)
            {
                return $"The C#/.NET backend cannot represent packed storage of {length} bytes; its contiguous value storage supports at most {int.MaxValue} bytes";
            }
        }

        return null;
    }

    internal static string? MemberError(EnumType type, EnumMember member)
    {
        if(member.DeclarationNode?.Count is not null)
        {
            return "Only '_' can skip bits in a packed enum";
        }

        if(member.FlagBits is not { } bits)
        {
            return "A packed enum member requires a constant built from nonnegative whole numbers, earlier members and bitwise operators";
        }

        if(bits.GetBitLength() > type.FlagWidth)
        {
            return $"Member '{member.Name}' needs {bits.GetBitLength()} bits but its packed enum has {type.FlagWidth} bits";
        }

        var singles = FlagSet.FlagMembers(type).Aggregate(BigInteger.Zero, (mask, flag) => mask | FlagSet.Bits(flag)!.Value);
        return (bits & ~singles) != 0 ? $"Every flag needs a member that is that flag alone; '{member.Name}' turns on an unnamed flag" : null;
    }
}