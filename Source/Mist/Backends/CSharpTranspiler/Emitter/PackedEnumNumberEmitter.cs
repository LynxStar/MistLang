using System.Numerics;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static class PackedEnumNumberEmitter
{
    public static string? Cast(CastExpression cast, DiagnosticBag diagnostics)
    {
        var flags = PackedEnumNumbers.Of(cast.Operand.Type, cast.TargetType)
            ?? (cast.LookupParameterType is not null && EnumClosings.Declared(cast.TargetType) is { Packing: not null } targetFlags ? targetFlags : null);
        if(cast.Operator is not null || flags is null)
        {
            return null;
        }

        var operand = BodyEmitter.Render(cast.Operand, diagnostics);
        var target = TypeNameEmitter.Emit(cast.TargetType);
        if(EnumClosings.Declared(PackedStorage.Unwrap(cast.TargetType)) is null)
        {
            return $"unchecked(({target})({(NativeEnum.Holds(flags) ? operand : $"({operand}).Numberλ()")}))";
        }

        operand = CastLowering.Argument(cast, operand);
        var held = BodyEmitter.TemporaryName();
        var width = (int)flags.FlagWidth;
        var mask = (BigInteger.One << width) - 1;
        var allowed = (flags.OwnedFlags | flags.SkippedFlags) & mask;
        var raw = $"unchecked((ulong)({held}))";
        var source = flags.UnderlyingType!;
        var signed = source.FullyQualifiedName is "Standard.SByte" or "Standard.Int16" or "Standard.Int32" or "Standard.Int64";
        if(signed && width < 64)
        {
            raw = $"({raw} & {mask}UL)";
        }

        var decoded = NativeEnum.Holds(flags) ? $"unchecked(({target})({raw} & {flags.OwnedFlags}UL))" : $"{target}.FromNumberλ({raw} & {flags.OwnedFlags}UL)";
        return $"(({operand}) switch {{ var {held} => ({raw} & ~{allowed}UL) == 0 ? ({target}?)({decoded}) : null }})";
    }
}