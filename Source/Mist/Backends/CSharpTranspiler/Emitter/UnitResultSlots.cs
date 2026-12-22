using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// A function slot whose declared result is a type parameter, filled where that parameter closes to void, as a
/// void lambda or method group passed to a generic <c>Call</c> taking a function of its <c>R</c>
/// (type-argument-inference Requirement 11.3). Mist sees a function of void, which <see cref="TypeNameEmitter"/>
/// spells Action, but the C# slot is the declaration closed over <c>Standard.Void</c>: a Func that wants a value
/// back. So the function placed there returns the unit instance after its body runs (first-class-functions
/// Requirement 5.5). A task of the parameter is the same slot to an async lambda, whose body supplies the task's
/// result; anything else placed there already holds a C# task without one.
/// </summary>
internal static class UnitResultSlots
{
    public static bool Yields(Expression argument, IMistType declared, IMistType closed)
    {
        return declared is IFunctionType open
            && closed is IFunctionType shut
            && (Opens(open.ReturnType, shut.ReturnType)
                || (argument is LambdaExpression { IsAsync: true }
                    && TaskResult.Of(open.ReturnType) is { } result
                    && TaskResult.Of(shut.ReturnType) is { } yielded
                    && Opens(result, yielded)));
    }

    public static string Function(IFunctionType function)
    {
        var result = TypeNameEmitter.Emit(function.ReturnType);
        if(TaskResult.Of(function.ReturnType) is { } yielded && OptionalUnion.IsVoid(yielded))
        {
            result = $"{result}<{TypeNameEmitter.Emit(yielded)}>";
        }

        return $"{TypeNames.Of("System.Func")}<{string.Join(", ", function.ParameterTypes.Select(TypeNameEmitter.Emit).Append(result))}>";
    }

    private static bool Opens(IMistType declared, IMistType closed)
    {
        return OptionalUnion.IsVoid(closed) && !OptionalUnion.IsVoid(declared);
    }
}