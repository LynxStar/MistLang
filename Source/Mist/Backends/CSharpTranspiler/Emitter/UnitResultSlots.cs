using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramAnalysis;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// A function slot, optional or not, whose declared result is a type parameter or a task of one, filled where that
/// parameter closes to void, as a void lambda or method group passed to a generic <c>Call</c> taking a function of
/// its <c>R</c> (type-argument-inference Requirement 11.3). Mist sees a function of void, which
/// <see cref="TypeNameEmitter"/> spells Action, but the C# slot is the declaration closed over <c>Standard.Void</c>: a
/// Func that wants a value back. So the function placed there returns the unit instance after its body runs
/// (first-class-functions Requirement 5.5), and a value that already is a C# Action or a Func of a bare task is
/// wrapped in one that does. A value whose own C# type came from the same kind of declaration fits as it stands,
/// whether a member declares it or a base clause writes it for the type parameter the member declares.
/// </summary>
internal static class UnitResultSlots
{
    public static bool Yields(IMistType declared, IMistType closed)
    {
        return Callable(declared) is { } open && Callable(closed) is { } shut
            && (YieldsDirectly(open, shut)
                || (TaskResult.Of(open.ReturnType) is { } result && TaskResult.Of(shut.ReturnType) is { } yielded && Opens(result, yielded)));
    }

    public static bool YieldsDirectly(IFunctionType declared, IFunctionType closed)
    {
        return Opens(declared.ReturnType, closed.ReturnType);
    }

    public static string? Slot(IMistType declared, IMistType closed)
    {
        return Yields(declared, closed) ? $"{Function(Callable(closed)!)}{(OptionalUnion.IsOptional(closed) ? "?" : "")}" : null;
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

    public static bool HoldsItsSpelledType(Expression value, IMistType? enclosing)
    {
        return Operands.Selected(value).All(leaf => leaf switch
        {
            LambdaExpression or FunctionReferenceExpression or LocalReferenceExpression => true,
            FieldReferenceExpression { Field: { DeclaringType: { } declaring } field } => pathFrom(enclosing, declaring) is { } path
                ? spells(field.Type, null, path) : !CSharpEmitterV2.IsOpen(field.Type),
            PropertyReferenceExpression { Property: var property, BaseConstructions: var path } => spells(property.Type, null, path),
            MemberAccessExpression { Member: FieldResult { Field: var field, BaseConstructions: var path }, Receiver: var receiver } => spells(field.Type, receiver, path),
            MemberAccessExpression { Member: PropertyResult { Property: var property, BaseConstructions: var path }, Receiver: var receiver }
                => spells(property.Type, receiver, path),
            InvocationExpression { Method: { } method } call => spells(method.ReturnType, Operands.ReceiverOf(call), call.ReceiverPath),
            InvocationExpression { Method: null, Receiver: var called } => HoldsItsSpelledType(called, enclosing),
            IndexExpression { Indexer: { } indexer, Receiver: var receiver } index => spells(indexer.Type, receiver, index.ReceiverPath),
            IndexExpression { ReceiverPath: { Count: > 0 } path, Receiver: var receiver }
                => path[^1].TypeArguments.All(argument => spells(argument, receiver, path.Take(path.Count - 1))),
            IndexExpression { Receiver: var receiver } => HoldsItsSpelledType(receiver, enclosing),
            _ => false,
        });

        bool spells(IMistType declared, Expression? receiver, IEnumerable<ConstructedType> path)
        {
            var written = Written(declared, path);
            return !CSharpEmitterV2.IsOpen(written)
                || (Bare(written) is not null
                    && (receiver is null or TypeReferenceExpression or ThisExpression || HoldsItsSpelledType(receiver, enclosing)));
        }

        static IReadOnlyList<ConstructedType>? pathFrom(IMistType? enclosing, MemberType declaring)
        {
            return ((enclosing as ConstructedType)?.Definition ?? enclosing) is MistType start ? Ancestry.PathTo(start, declaring) : null;
        }
    }

    private static IMistType Written(IMistType declared, IEnumerable<ConstructedType> path)
    {
        foreach(var step in path.Reverse())
        {
            if(Bare(declared) is not { } parameter)
            {
                break;
            }

            for(var construction = step; construction is not null; construction = construction.Enclosing)
            {
                var position = (construction.Definition as MemberType)?.TypeParametersList.IndexOf(parameter) ?? -1;
                if(position >= 0)
                {
                    declared = construction.TypeArguments[position];
                    break;
                }
            }
        }

        return declared;
    }

    private static TypeParameter? Bare(IMistType type)
    {
        return (OptionalUnion.InnerType(type) ?? type) as TypeParameter;
    }

    private static bool Opens(IMistType declared, IMistType closed)
    {
        return OptionalUnion.IsVoid(closed) && !OptionalUnion.IsVoid(declared);
    }
}