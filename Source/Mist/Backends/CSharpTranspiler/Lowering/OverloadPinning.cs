using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The overload Mist bound, kept when the target would choose another. A body is emitted more than
/// once under a different <c>this</c> or type arguments -- an abstract's default restated into each
/// conformer, a base struct's members flattened into a derived one, a generic specialized per union
/// instantiation -- and Roslyn resolves a call written by name against the types it sees there, so
/// a <c>this</c>, type-parameter-typed, or callable argument to an overloaded member can pick an
/// overload the program never bound and the analysis never judged. Casting it to the selected
/// parameter's type pins the call.
/// </summary>
internal static class OverloadPinning
{
    public static string? CastFor(Expression argument, Parameter parameter, Method? callee)
    {
        return CastFor(argument, parameter, parameter.Type, callee);
    }

    public static string? CastFor(Expression argument, Parameter parameter, IMistType closedTarget, Method? callee)
    {
        var target = argument is LambdaExpression or FunctionReferenceExpression ? closedTarget : parameter.Type;
        return callee is not null && !parameter.Modifier.IsRef ? CastFor(argument, target, callee is Operator || Overloaded(callee)) : null;
    }

    public static string? CastForArgument(Expression argument, Parameter parameter, IMistType closedTarget, Method? callee)
    {
        if(argument is not TupleLiteralExpression)
        {
            return CastFor(argument, parameter, closedTarget, callee);
        }

        return CastForArgument(argument, parameter.Type, closedTarget,
            callee is not null && !parameter.Modifier.IsRef && Overloaded(callee));
    }

    public static string? CastForArgument(Expression argument, IMistType declaredTarget, IMistType closedTarget, bool overloaded)
    {
        if(argument is not TupleLiteralExpression tuple)
        {
            return CastFor(argument, argument is LambdaExpression or FunctionReferenceExpression ? closedTarget : declaredTarget, overloaded);
        }

        return overloaded && !UnknownUnions.Widens(tuple.Type, closedTarget) && NeedsTupleTarget(tuple, closedTarget)
            ? TypeNameEmitter.Emit(closedTarget)
            : null;
    }

    public static string? CastFor(Expression argument, IMistType target, bool overloaded)
    {
        if(!overloaded || UnknownUnions.Widens(argument.Type, target))
        {
            return null;
        }

        if(argument is LambdaExpression or FunctionReferenceExpression)
        {
            return argument is LambdaExpression { UnionCarrierDelegateType: not null }
                || DelegateShape.Of(target) is null
                || DelegateLowering.NeedsConstruction(argument.Type, target)
                    ? null
                    : TypeNameEmitter.Emit(target);
        }

        if(argument is not ThisExpression && argument.Type is not TypeParameter)
        {
            return null;
        }

        return target is not (UnknownType or MemberType or ConstructedType { Definition: MemberType }) || Mentions(target) ? null : TypeNameEmitter.Emit(target);
    }

    private static bool NeedsTupleTarget(TupleLiteralExpression tuple, IMistType target)
    {
        if(TypeNameEmitter.TupleSlots(target) is not { } slots || slots.Count != tuple.Elements.Count)
        {
            return false;
        }

        return tuple.Elements.Zip(slots).Any(pair => pair.First switch
        {
            LambdaExpression lambda => CastFor(lambda, pair.Second, overloaded: true) is not null,
            TupleLiteralExpression nested => NeedsTupleTarget(nested, pair.Second),
            _ => pair.First.Type is TypeParameter
                && !ConversionRelation.IsWithin(pair.First.Type, pair.Second)
                && ConversionClassifier.IsFree(pair.First.Type, pair.Second, interner: null),
        });
    }

    public static string? CastForIndex(IndexExpression access)
    {
        if(access is not { Indexer: { ParametersList: [var slot] } indexer })
        {
            return null;
        }

        var target = access.ParameterType ?? slot.Type;
        return access.Index is VoidLiteralExpression { Reading: VoidReading.Absence } absence
            ? OptionalUnion.IsOptional(TypeNameEmitter.Closed(absence.Type)) && OptionalUnion.InnerType(TypeNameEmitter.Closed(target)) is { } inner && !Mentions(inner)
                ? TypeNameEmitter.Emit(target)
                : null
            : CastForArgument(access.Index, slot.Type, target, Overloaded(indexer));
    }

    private static bool Overloaded(Indexer indexer)
    {
        var count = 0;

        for(var owner = indexer.DeclaringType; owner is not null; owner = owner is ConcreteType { BaseType: { } baseType } ? Definition(baseType) : null)
        {
            count += owner.IndexersList.Count(candidate => candidate.ParametersList.Count == indexer.ParametersList.Count);
        }

        return count > 1;
    }

    private static bool Overloaded(Method callee)
    {
        if(callee is Constructor { DeclaringType: ConcreteType built })
        {
            return built.ConstructorsList.Count(candidate => !candidate.Modifiers.IsStatic && candidate.ParametersList.Count == callee.ParametersList.Count) > 1;
        }

        var count = 0;

        for(var owner = callee.DeclaringType; owner is not null; owner = owner is ConcreteType { BaseType: { } baseType } ? Definition(baseType) : null)
        {
            count += owner.MethodsList.Count(method => method.Name == callee.Name && method.ParametersList.Count == callee.ParametersList.Count);
        }

        return count > 1;
    }

    private static MemberType? Definition(IMistType type)
    {
        return (type is ConstructedType constructed ? constructed.Definition : type) as MemberType;
    }

    private static bool Mentions(IMistType type)
    {
        return type switch
        {
            TypeParameter => true,
            ConstructedType constructed => constructed.TypeArguments.Any(Mentions),
            _ => false,
        };
    }
}