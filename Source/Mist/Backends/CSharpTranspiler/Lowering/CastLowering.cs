using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The operand of a cast, converted to the parameter type of the conversion function the cast calls when
/// it is not already that type. Mist matches the operand as an argument, so it may reach the parameter
/// through a conversion of its own -- another enum, a union carrier, a declared implicit operator. A C#
/// cast applies at most one user-defined conversion, and each of those is one, so the operand must reach
/// the parameter in a cast of its own before the called operator can take it: <c>((Feet)(Meters)(reading))</c>.
/// That limit is C#'s, not Mist's, which is why it is lowered here rather than refused. An implicit
/// conversion spells both ends as casts for the same reason, and because C# would otherwise choose the
/// operator again by rules of its own. Regex to String is the one step no cast can spell, the CLR type
/// declaring no conversion, so it reads the pattern instead wherever it falls.
/// </summary>
internal static class CastLowering
{
    public static bool ByLocation(CastOperator? operation)
    {
        return operation is { IsSupplied: false, CopiesClone: false, ClonesThrough: null }
            && ArgumentKeywords.BorrowsByRef(AsyncPromotion.Declaration(operation).ParametersList[0], operation);
    }

    public static string LocationName(CastOperator operation)
    {
        var declaring = (ConcreteType)operation.DeclaringType!;
        var index = declaring.CastOperatorsList.IndexOf(operation);
        return TakesSlotValues(operation) ? $"{SlotAnchors.Stored}BorrowCast{index}" : $"__mistBorrowCast{index}";
    }

    public static string LocationCall(
        CastOperator operation, Expression operand, IMistType? parameter, IMistType result, TypeSubstitution closing, DiagnosticBag diagnostics)
    {
        var routed = TakesSlotValues(operation);
        var declaring = routed
            ? OperatorMethods.Owner(operation, result, closing)
            : UnsafeReach.ClosedOwner(operation.DeclaringType!, parameter ?? operand.Type, result);
        var writer = new CSharpWriter();
        writer.Append($"{TypeNameEmitter.EmitNamed(declaring)}.{LocationName(operation)}(");

        foreach(var value in (routed ? BodyEmitter.SlotValues(declaring, diagnostics) : []).Concat(OperatorMethods.HiddenArguments(operation, declaring)))
        {
            writer.Append($"{value}, ");
        }

        BodyEmitter.EmitArguments([operand], operation.ParametersList, parameter is null ? null : [parameter], writer, diagnostics, operation);
        writer.Append(")");
        return writer.ToString();
    }

    private static bool TakesSlotValues(CastOperator operation)
    {
        return OperatorMethods.Applies(operation) && SlotRoutes.Carried(operation.DeclaringType!).Count > 0;
    }

    public static string Argument(CastExpression cast, string operand, bool entered = false)
    {
        if(cast.ParameterType is not { } parameter)
        {
            return UnknownUnions.Widening(cast.Operand.Type, cast.Type, operand) ?? OperatorChains.Unwound(cast.Operand.Type, cast.Type, operand);
        }

        return entered ? Entered(parameter, operand) : Argument(cast.Operand, parameter, cast.Operator, operand);
    }

    /// <summary>
    /// A CLR enum has no lookup function to call, and a C# cast to one reinterprets the number without asking
    /// whether a member holds it, so the converted value is kept only where a member does.
    /// </summary>
    public static string ClrEnumLookup(CastExpression cast, string operand)
    {
        var target = TypeNameEmitter.Emit(cast.TargetType);
        var held = BodyEmitter.TemporaryName();

        return $"((({target})({Argument(cast, operand)})) switch {{ var {held} when {TypeNames.Of("System.Enum")}.IsDefined({held}) => {held}, _ => ({target}?)null }})";
    }

    public static string Implicit(ImplicitConversionExpression conversion, string operand, DiagnosticBag? diagnostics = null, bool entered = false)
    {
        if(conversion is not { Operator: { } called, ParameterType: { } parameter })
        {
            return PositionArguments.Mentions(conversion.Operand.Type) && !PositionArguments.Mentions(conversion.TargetType)
                ? $"(({TypeNameEmitter.Emit(conversion.TargetType)})(object)({operand}))"
                : UnknownUnions.Widening(conversion.Operand.Type, conversion.TargetType, operand) ?? operand;
        }

        var argument = entered ? Entered(parameter, operand) : Argument(conversion.Operand, parameter, called, operand);
        var result = ReadsPattern(called, parameter) ? Pattern(argument)
            : OperatorMethods.Applies(called) ? OperatorMethods.Call(called, OperatorMethods.Owner(called, conversion.Type, conversion.OperatorClosing), [argument], diagnostics)
            : ViewConversions.Leave(called, conversion.Type, parameter, argument) ?? CoincidingConversions.Call(called, conversion.Type, conversion.OperatorClosing, argument)
                ?? $"(({TypeNameEmitter.Emit(conversion.Type)})({argument}))";

        return Widen(conversion, result);
    }

    public static string Widen(ImplicitConversionExpression conversion, string result)
    {
        if(conversion.TargetType is UnionType carrier && !OptionalUnion.IsOptional(carrier) && !ConversionRelation.IsIdentity(conversion.Type, carrier))
        {
            result = UnionEntry.Factory(conversion.Type, carrier) is { } entry
                ? $"{entry}({result})"
                : $"(({TypeNameEmitter.Emit(carrier)})({result}))";
        }

        result = UnknownUnions.Widening(conversion.Type, conversion.TargetType, result) ?? result;

        return RegexLowering.Is(conversion.Type) && !ConversionClassifier.IsFree(conversion.Type, conversion.TargetType, interner: null)
            ? Pattern(result)
            : result
            ;
    }

    public static bool ReadsPattern(CastOperator called, IMistType? parameter)
    {
        return called.IsSupplied && RegexLowering.Is(parameter);
    }

    public static string Pattern(string regex)
    {
        return RegexLowering.PatternOf($"({regex})");
    }

    private static string Entered(IMistType parameter, string operand)
    {
        return $"({TypeNameEmitter.Emit(parameter)})({operand})";
    }

    private static string Argument(Expression value, IMistType parameter, CastOperator? called, string operand)
    {
        if(called is not null && OperatorMethods.HasUnknownSource(called) && OperatorMethods.Applies(called))
        {
            return UnknownUnions.Widening(value.Type, parameter, operand) ?? $"({TypeNameEmitter.EmitOptional(parameter)})({operand})";
        }

        if(called is not null && OperatorMethods.Applies(called) && OperatorMethods.IsDynamic(called.SourceParameter.Type))
        {
            return $"(object)({Step(value.Type, parameter, operand)})";
        }

        return called is { IsSupplied: false } && (OverloadPinning.CastFor(value, parameter, overloaded: true)
                ?? (value is ThisExpression ? InheritedStructOperands.Conversion(value, parameter) : null)) is { } pinned
            ? $"({pinned})({operand})"
            : Step(value.Type, parameter, operand);
    }

    private static string Step(IMistType from, IMistType parameter, string operand)
    {
        if(UnknownUnions.Widening(from, parameter, operand) is { } widened)
        {
            return widened;
        }

        if(RegexLowering.Is(from) && !ConversionClassifier.IsFree(from, parameter, interner: null))
        {
            var pattern = Pattern(operand);

            return parameter.FullyQualifiedName == WellKnownTypes.String.FullyQualifiedName
                ? pattern
                : $"({TypeNameEmitter.Emit(parameter)})({pattern})";
        }

        return ConversionRelation.IsIdentity(from, parameter)
            ? operand
            : $"({TypeNameEmitter.Emit(parameter)})({OperatorChains.Unwound(from, parameter, operand)})"
            ;
    }
}