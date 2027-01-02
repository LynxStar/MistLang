using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal static class NumericOperands
{
    private static readonly string[] PromotionOrder =
        ["Standard.Decimal", "Standard.Double", "Standard.Single", "Standard.UInt64", "Standard.Int64", "Standard.UInt32"];

    public static bool Is(IMistType operand, string name)
    {
        return operand.FullyQualifiedName == name;
    }

    public static bool IsSigned(IMistType operand)
    {
        return Is(operand, "Standard.Int32") || Is(operand, "Standard.Int16") || Is(operand, "Standard.SByte");
    }

    public static bool IsUnsigned(IMistType operand)
    {
        return Is(operand, "Standard.Byte") || Is(operand, "Standard.UInt16") || Is(operand, "Standard.UInt32")
            || Is(operand, "Standard.UInt64") || Is(operand, "Standard.Char");
    }

    public static bool IsNumeric(IMistType operand)
    {
        return IsSigned(operand) || IsUnsigned(operand) || Is(operand, "Standard.Int64") || Is(operand, "Standard.Double")
            || Is(operand, "Standard.Single") || Is(operand, "Standard.Decimal");
    }

    public static int Width(IMistType operand)
    {
        return operand.FullyQualifiedName switch
        {
            "Standard.SByte" => 8,
            "Standard.Byte" => 8,
            "Standard.Int16" => 16,
            "Standard.UInt16" => 16,
            "Standard.Char" => 16,
            "Standard.Int32" => 32,
            "Standard.UInt32" => 32,
            "Standard.Int64" => 64,
            "Standard.UInt64" => 64,
            _ => 0
        };
    }

    public static string? Promoted(IMistType left, IMistType right)
    {
        if(!IsNumeric(left) || !IsNumeric(right))
        {
            return null;
        }

        foreach(var candidate in PromotionOrder)
        {
            if(Is(left, candidate) || Is(right, candidate))
            {
                if(candidate == "Standard.UInt32" && (IsSigned(left) || IsSigned(right)))
                {
                    return "Standard.Int64";
                }

                return candidate;
            }
        }

        return "Standard.Int32";
    }
}