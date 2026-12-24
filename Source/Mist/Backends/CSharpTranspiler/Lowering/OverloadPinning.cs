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
/// parameter's type pins the call. C# also converts a switch arm by arm, so its constants reach a
/// slot the switch's own type does not. The overloads that offer such a slot can sit where the callee
/// does not show them, on another constraint or a base abstract, so a switch is pinned without
/// counting them, and only one that already has the slot's type is left bare. An intrinsic declares fewer
/// overloads than the CLR member it names: <c>Math.Max</c> of a <c>byte</c> beside a constant that also fits one ties
/// an overload Mist never saw, so the narrower argument names its slot.
/// </summary>
internal static class OverloadPinning
{
    public static string? CastFor(Expression argument, Parameter parameter, Method? callee)
    {
        return CastFor(argument, parameter, parameter.Type, callee);
    }

    public static string? CastFor(Expression argument, Parameter parameter, IMistType closedTarget, Method? callee)
    {
        if(IntegralSwitch(argument) is not null)
        {
            return CastForSwitch(argument, parameter, closedTarget, callee);
        }

        var target = argument is LambdaExpression or FunctionReferenceExpression ? closedTarget : parameter.Type;
        return callee is not null && !parameter.Modifier.IsRef ? CastFor(argument, target, callee is Operator || Overloaded(callee)) : null;
    }

    public static string? CastForRestated(Expression argument, Parameter parameter, IMistType? closedTarget, Method? callee, int arguments)
    {
        return callee is not null && !parameter.Modifier.IsRef && !AsyncLentLocations.TakesCell(callee, parameter) && RestatedCalls.Rivalled(callee, arguments)
            ? Unspelled(argument, closedTarget ?? parameter.Type) : null;
    }

    private static string? Unspelled(Expression argument, IMistType target)
    {
        return !AnonymousReach.Mentions(target) && TypeNameEmitter.Emit(target) is var spelled && !IsSpelled(argument, spelled) ? spelled : null;
    }

    private static bool IsSpelled(Expression argument, string target)
    {
        return argument switch
        {
            ImplicitConversionExpression { Operator: null } conversion => IsSpelled(conversion.Operand, target),
            LiteralExpression => target is "int" or "string" or "bool" && TypeNameEmitter.Emit(argument.Type) == target,
            VoidLiteralExpression or DefaultExpression or LambdaExpression or FunctionReferenceExpression or TupleLiteralExpression or SwitchExpression => false,
            _ => !AnonymousReach.Mentions(argument.Type) && TypeNameEmitter.Emit(argument.Type) == target,
        };
    }

    public static string? CastForSwitch(Expression argument, Parameter parameter, IMistType closedTarget, Method? callee)
    {
        return callee is null || parameter.Modifier.IsRef
            ? null
            : CastForSwitch(argument, closedTarget, exactMayTie: callee.ParametersList.Count > 1 && (callee is Operator || Overloaded(callee)));
    }

    public static string? CastBesideConstant(IReadOnlyList<Expression> arguments, int index, Method callee)
    {
        var slots = callee.ParametersList;

        return callee.Modifiers.IsIntrinsic && slots.Count > 1 && slots.Count == arguments.Count
            && isIntegral(index) && !HasSlotType(arguments[index], slots[index].Type)
            && arguments.Where((argument, i) => i != index && isIntegral(i) && HasSlotType(argument, slots[i].Type)).Any()
                ? TypeNameEmitter.Emit(slots[index].Type)
                : null;

        bool isIntegral(int i)
        {
            return IntegralConstant.IsIntegral(arguments[i].Type) && IntegralConstant.IsIntegral(slots[i].Type);
        }
    }

    private static bool HasSlotType(Expression argument, IMistType slot)
    {
        return IntegralSwitch(argument) is { } choice
            ? choice.Arms.Any(arm => HasSlotType(arm.Result, slot))
            : ConversionRelation.IsIdentity(argument.Type, slot);
    }

    private static string? CastForSwitch(Expression argument, IMistType target, bool exactMayTie)
    {
        return IntegralSwitch(argument) is { } choice && !CSharpEmitterV2.IsOpen(target)
            && (exactMayTie || !ConversionRelation.IsIdentity(choice.Type, target))
                ? TypeNameEmitter.Emit(target)
                : null;
    }

    public static SwitchExpression? IntegralSwitch(Expression argument)
    {
        return argument switch
        {
            ImplicitConversionExpression { Operator: null } conversion => IntegralSwitch(conversion.Operand),
            CloneExpression clone => IntegralSwitch(clone.Source),
            ResultIdentityExpression identity => IntegralSwitch(identity.Operand),
            InvocationExpression call when IntrinsicCalls.ClonedAsItself(call) is { } source => IntegralSwitch(source),
            SwitchExpression choice when HoldsIntegral(choice.Type) => choice,
            _ => null,
        };
    }

    private static bool HoldsIntegral(IMistType type)
    {
        return IntegralConstant.IsIntegral(type) || (TypeNameEmitter.TupleSlots(type) is { } slots && slots.Any(HoldsIntegral));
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
            return CastFor(argument, argument is LambdaExpression or FunctionReferenceExpression || IntegralSwitch(argument) is not null ? closedTarget : declaredTarget, overloaded);
        }

        return overloaded && !UnknownUnions.Widens(tuple.Type, closedTarget) && NeedsTupleTarget(tuple, closedTarget)
            ? TypeNameEmitter.Emit(closedTarget)
            : null;
    }

    public static string? CastFor(Expression argument, IMistType target, bool overloaded)
    {
        if(IntegralSwitch(argument) is not null)
        {
            return CastForSwitch(argument, target, exactMayTie: false);
        }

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
            return argument.Type is ITupleType ? null : ClosedOperands.CastAt(argument.Type, target);
        }

        return target is not (UnknownType or MemberType or ConstructedType { Definition: MemberType }) || Mentions(target) ? null : TypeNameEmitter.Emit(target);
    }

    public static string? CastForBinder(Expression argument, IMistType target)
    {
        var slot = argument is not TupleLiteralExpression && OptionalUnion.IsOptional(target) ? OptionalUnion.InnerType(target)! : target;
        return LacksType(argument) ? CastForArgument(argument, slot, slot, overloaded: true) : null;
    }

    public static bool LacksType(Expression argument)
    {
        return argument is LambdaExpression or FunctionReferenceExpression || (argument is TupleLiteralExpression tuple && tuple.Elements.Any(LacksType));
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
            _ when IntegralSwitch(pair.First) is not null => CastForSwitch(pair.First, pair.Second, exactMayTie: false) is not null,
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
            : access.Receiver is ThisExpression && AbsorbedOverloads.Rechooses(indexer, BodyEmitter.BodyWriter, BodyEmitter.EnclosingType) ? TypeNameEmitter.Emit(target)
            : CastForArgument(access.Index, slot.Type, target, Overloaded(indexer))
                ?? (access.Receiver is ThisExpression && RestatedCalls.Rivalled(indexer) ? Unspelled(access.Index, target) : null)
                ?? (LacksType(access.Index) && RuntimeBinding.MayReach([access.Receiver]) ? CastForBinder(access.Index, target) : null);
    }

    public static bool IsOverloadedInBlock(Method? callee, int arguments)
    {
        var selected = callee?.SourceDeclaration ?? callee;
        return selected?.DeclaringBlock?.MethodsList.Exists(other => !ReferenceEquals(other, selected) && other.Name == selected.Name
            && ValuePack.AcceptsCount(other.ParametersList, arguments)) == true;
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