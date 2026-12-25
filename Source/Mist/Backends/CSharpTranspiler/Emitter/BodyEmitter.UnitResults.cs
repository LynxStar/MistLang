using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    [ThreadStatic]
    private static LambdaExpression? unitResult;

    [ThreadStatic]
    private static bool returnsUnit;

    [ThreadStatic]
    private static ConstructorExit? activeConstructorExit;

    private static string UnitReturn => $"return {TypeNames.Of("Standard.Void")}.Instance;";

    private static bool YieldsUnit(LambdaExpression lambda)
    {
        return ReferenceEquals(unitResult, lambda);
    }

    internal static void EmitReturningUnit(bool unit, Block body, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var enclosing = returnsUnit;
        var enclosingExit = activeConstructorExit;
        returnsUnit = unit;
        activeConstructorExit = null;

        try
        {
            EmitBlock(body, writer, diagnostics);
        }
        finally
        {
            returnsUnit = enclosing;
            activeConstructorExit = enclosingExit;
        }

        if(unit && body.Statements is not [.., ReturnStatement])
        {
            writer.WriteLine(UnitReturn);
        }
    }

    private static string BareReturn()
    {
        if(activeConstructorExit is { } exit)
        {
            exit.Used = true;
            return $"goto {exit.Label};";
        }

        return returnsUnit ? UnitReturn : "return;";
    }

    internal sealed class ConstructorExit(int index)
    {
        public string Label { get; } = $"ǀEndStaticConstructorǀ{index}";

        public bool Used { get; set; }
    }

    private static bool EmitUnitResult(
        Expression argument, Parameter? parameter, IMistType? closedTarget, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(parameter is null || !UnitResultSlots.Yields(parameter.Type, closedTarget ?? argument.Type)
            || UnitResultSlots.Callable(argument.Type) is not { } supplied)
        {
            return false;
        }

        var completes = TaskResult.Of(supplied.ReturnType) is not null;
        switch(argument)
        {
            case LambdaExpression lambda when lambda.IsAsync || !completes:
                var enclosing = unitResult;
                unitResult = lambda;

                try
                {
                    EmitExpression(lambda, writer, diagnostics);
                }
                finally
                {
                    unitResult = enclosing;
                }

                return true;

            case FunctionReferenceExpression group when !completes && group.Type is IFunctionType function:
                if((boundParts?.GetValueOrDefault(group) ?? UnitHoisting.Substitution(group)) is { } bound)
                {
                    var parameters = TypeNameEmitter.Expand(function.ParameterTypes);
                    var arguments = string.Join(", ", parameters.Select((_, i) => $"__arg{i}"));
                    writer.Append($"({arguments}) => {{ {bound}({arguments}); {UnitReturn} }}");
                    return true;
                }

                var unitFunction = UnitResultSlots.Function(function);
                if(EmitCapturedMethodGroup(group, writer, diagnostics, unitFunction))
                {
                    return true;
                }

                writer.Append(RespelledGroups.Lambda(
                    group,
                    group.Receiver is { } receiver && !group.Method.Modifiers.IsStatic ? Render(receiver, diagnostics) : null,
                    diagnostics,
                    unitFunction));
                return true;

            default:
                if(!UnitResultSlots.HoldsItsSpelledType(argument, EnclosingType ?? FieldReceiver.Emitting))
                {
                    return false;
                }

                EmitUnitAdapter(argument, supplied, completes, writer, diagnostics);
                return true;
        }
    }

    private static void EmitUnitAdapter(
        Expression value, IFunctionType function, bool completes, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var held = TemporaryName();
        var absent = OptionalUnion.IsOptional(value.Type);
        var arguments = string.Join(", ", TypeNameEmitter.Expand(function.ParameterTypes).Select((_, i) => $"__arg{i}"));
        var call = $"{(completes ? "await " : "")}{held}({arguments})";
        var adapter = $"{(completes ? "async " : "")}({arguments}) => {{ {call}; {UnitReturn} }}";

        writer.Append($"(({TypeNames.Of("System.Func")}<{TypeNameEmitter.Emit(value.Type)}, {UnitResultSlots.Function(function)}{(absent ? "?" : "")}>)");
        writer.Append($"({held} => {(absent ? $"{held} is null ? null : " : "")}{adapter}))(");
        EmitExpression(value, writer, diagnostics);
        writer.Append(")");
    }
}