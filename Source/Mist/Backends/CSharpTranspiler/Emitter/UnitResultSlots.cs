using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramAnalysis;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// A function slot, optional or not, whose declared result is a type parameter, filled where that parameter closes to void, as a void lambda or method group passed to a generic <c>Call</c> taking a function of
/// its <c>R</c> (type-argument-inference Requirement 11.3). Mist sees a function of void, which
/// <see cref="TypeNameEmitter"/> spells Action, but the C# slot is the declaration closed over <c>Standard.Void</c>: a
/// Func that wants a value back. So the function placed there returns the unit instance after its body runs
/// (first-class-functions Requirement 5.5), and a value that already is a C# Action is wrapped in one that does. A
/// value whose own C# type came from the same kind of declaration fits as it stands. A task of the parameter is the
/// same slot to an async lambda, whose body supplies the task's result.
/// </summary>
internal static class UnitResultSlots
{
    public static bool Yields(Expression argument, IMistType declared, IMistType closed)
    {
        return Callable(declared) is { } open && Callable(closed) is { } shut
            && (Opens(open.ReturnType, shut.ReturnType)
                || (argument is LambdaExpression { IsAsync: true }
                    && TaskResult.Of(open.ReturnType) is { } result
                    && TaskResult.Of(shut.ReturnType) is { } yielded
                    && Opens(result, yielded)));
    }

    public static string? Slot(Expression argument, IMistType declared, IMistType closed)
    {
        return Yields(argument, declared, closed) ? $"{Function(Callable(closed)!)}{(OptionalUnion.IsOptional(closed) ? "?" : "")}" : null;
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

    public static IFunctionType? Callable(IMistType type)
    {
        return (OptionalUnion.InnerType(type) ?? type) as IFunctionType;
    }

    public static bool HoldsItsSpelledType(Expression value)
    {
        return Operands.Selected(value).All(leaf => leaf switch
        {
            LambdaExpression or FunctionReferenceExpression or LocalReferenceExpression => true,
            FieldReferenceExpression { Field: var field } => spells(field.Type, null),
            PropertyReferenceExpression { Property: var property } => spells(property.Type, null),
            MemberAccessExpression { Member: FieldResult { Field: var field }, Receiver: var receiver } => spells(field.Type, receiver),
            MemberAccessExpression { Member: PropertyResult { Property: var property }, Receiver: var receiver } => spells(property.Type, receiver),
            InvocationExpression { Method: { } method } call => spells(method.ReturnType, Operands.ReceiverOf(call)),
            InvocationExpression { Method: null, Receiver: var called } => HoldsItsSpelledType(called),
            IndexExpression { Indexer: { } indexer, Receiver: var receiver } => spells(indexer.Type, receiver),
            IndexExpression { Receiver: var receiver } => HoldsItsSpelledType(receiver),
            _ => false,
        });

        static bool spells(IMistType declared, Expression? receiver)
        {
            return !CSharpEmitterV2.IsOpen(declared)
                || ((OptionalUnion.InnerType(declared) ?? declared) is TypeParameter
                    && (receiver is null or TypeReferenceExpression or ThisExpression || HoldsItsSpelledType(receiver)));
        }
    }

    private static bool Opens(IMistType declared, IMistType closed)
    {
        return OptionalUnion.IsVoid(closed) && !OptionalUnion.IsVoid(declared);
    }
}