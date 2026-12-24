using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramModel;

internal static class BitwiseOperators
{
    public static bool IsBinary(BinaryOperatorKind kind)
    {
        return kind is BinaryOperatorKind.BitwiseAnd or BinaryOperatorKind.BitwiseOr or BinaryOperatorKind.ExclusiveOr
            or BinaryOperatorKind.LeftShift or BinaryOperatorKind.RightShift;
    }

    public static bool IsShift(BinaryOperatorKind kind)
    {
        return kind is BinaryOperatorKind.LeftShift or BinaryOperatorKind.RightShift;
    }

    public static int Width(IMistType type)
    {
        return OperatorAdmissibility.Underlying(type).FullyQualifiedName switch
        {
            "Standard.SByte" or "Standard.Byte" => 8,
            "Standard.Int16" or "Standard.UInt16" or "Standard.Char" => 16,
            "Standard.Int32" or "Standard.UInt32" => 32,
            "Standard.Int64" or "Standard.UInt64" => 64,
            _ => 0,
        };
    }

    public static Int128? Fold(IMistType type, BinaryOperatorKind kind, Int128 left, Int128 right)
    {
        var width = Width(type);
        if(width == 0 || (IsShift(kind) && (right < 0 || right >= width)))
        {
            return null;
        }

        Int128? value = kind switch
        {
            BinaryOperatorKind.BitwiseAnd => left & right,
            BinaryOperatorKind.BitwiseOr => left | right,
            BinaryOperatorKind.ExclusiveOr => left ^ right,
            BinaryOperatorKind.LeftShift => left << (int)right,
            BinaryOperatorKind.RightShift => left >> (int)right,
            _ => null,
        };
        return value is { } result ? Truncate(type, result) : null;
    }

    public static Int128 Truncate(IMistType type, Int128 value)
    {
        var width = Width(type);
        var modulus = (Int128)1 << width;
        var bits = value & (modulus - 1);
        var signed = OperatorAdmissibility.Underlying(type).FullyQualifiedName is "Standard.SByte" or "Standard.Int16" or "Standard.Int32" or "Standard.Int64";
        return signed && bits >= modulus / 2 ? bits - modulus : bits;
    }
}