using Mist.ProgramModel.Construction.Binding;
using System.Runtime.CompilerServices;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

/// <summary>
/// Inference keys a type's static initialization as one member, including enum values the
/// target stores as static fields. Field reads trigger it; an explicit static constructor
/// also makes other uses triggers, as <see cref="IsPrecise"/> records.
/// </summary>
internal sealed class TypeInitializer
{
    private static readonly ConditionalWeakTable<MistType, TypeInitializer> Keys = [];

    private TypeInitializer(MistType type)
    {
        Type = type;
    }

    public MistType Type { get; }

    public bool IsPrecise => Type is ConcreteType concrete && concrete.ConstructorsList.Exists(constructor => constructor.Modifiers.IsStatic);

    public static TypeInitializer Of(MistType type)
    {
        return Keys.GetValue(type, declared => new TypeInitializer(declared));
    }

    public static IEnumerable<Trigger> TriggeredBy(object node)
    {
        switch(node)
        {
            case FieldReferenceExpression { Field: { Modifiers.IsStatic: true, DeclaringType: { } declaring } field }:
                yield return new Trigger(declaring, Precise: false, Named: null, field.Scope);
                break;

            case MemberAccessExpression { Member: FieldResult { Field: { Modifiers.IsStatic: true, DeclaringType: { } declaring } field } } access:
                yield return new Trigger(declaring, Precise: false, Named(access.Receiver), field.Scope);
                break;

            case MemberAccessExpression { Member: PropertyResult { Property: { Modifiers.IsStatic: true, DeclaringType: { } declaring } property } } access:
                yield return new Trigger(declaring, !property.HasBackingStorage, Named(access.Receiver), property.Scope);
                break;

            case PropertyReferenceExpression { Property: { Modifiers.IsStatic: true, DeclaringType: { } declaring } property }:
                yield return new Trigger(declaring, !property.HasBackingStorage, Named: null, property.Scope);
                break;

            case MemberAccessExpression { Member: EnumMemberResult found }:
                if(PurityJudge.DefinitionOf(found.DeclaringType) is MistType variant)
                {
                    yield return new Trigger(variant, Precise: false, Named: null);
                }

                break;

            case InvocationExpression call when StaticCall(call.Method, Operands.ReceiverOf(call)) is { } trigger:
                yield return trigger;
                break;

            case NewExpression allocation when allocation.Constructor is not null || PurityJudge.ImplicitConstructorOf(allocation) is not null:
                foreach(var built in Chain(allocation.Type))
                {
                    yield return new Trigger(built, Precise: true, allocation.Type);
                }

                break;

            case DefaultExpression fallback when PurityJudge.DefinitionOf(fallback.Type) is ConcreteType { IsIntrinsic: false }:
                foreach(var built in Chain(fallback.Type))
                {
                    yield return new Trigger(built, Precise: true, fallback.Type);
                }

                break;

            case CastExpression { LookupParameterType: not null, TargetType: var looked } when EnumClosings.Declared(looked) is { } target:
                yield return new Trigger(target, Precise: false, Named: null);
                break;

            case Expression when DeclaredOperator(node) is { DeclaringType: { } declaring } method:
                yield return new Trigger(declaring, Precise: true, Named: null, method.Scope);
                break;
        }
    }

    public static Trigger? StaticCall(Method? method, Expression? receiver)
    {
        return method is { Modifiers.IsStatic: true, DeclaringType: { } declaring }
            ? new Trigger(declaring, Precise: true, Named(receiver), method.Scope)
            : null;
    }

    private static Method? DeclaredOperator(object node)
    {
        return node switch
        {
            BinaryExpression binary => binary.Operator,
            CompoundAssignmentExpression compound => compound.Operator,
            UnaryExpression unary => unary.Operator,
            CastExpression cast => cast.Operator,
            ImplicitConversionExpression conversion => conversion.Operator,
            _ => null,
        };
    }

    public bool NotRunBy(Trigger trigger, MistType? scope)
    {
        return trigger.Precise && (!IsPrecise || (ReferenceEquals(Type, scope) && IsOwnInstantiation(trigger.Named)));
    }

    private static IMistType? Named(Expression? receiver)
    {
        return receiver is TypeReferenceExpression reference ? reference.ReferencedType : null;
    }

    private static bool IsOwnInstantiation(IMistType? named)
    {
        return named is not ConstructedType { Definition: MemberType definition } constructed
            || constructed.TypeArguments.Select((argument, i) => ReferenceEquals(argument, definition.TypeParametersList.ElementAtOrDefault(i))).All(same => same);
    }

    private static IEnumerable<MistType> Chain(IMistType type)
    {
        for(var built = PurityJudge.DefinitionOf(type) as ConcreteType; built is not null; built = built.BaseType is { } baseType ? PurityJudge.DefinitionOf(baseType) as ConcreteType : null)
        {
            yield return built;
        }
    }

    public IEnumerable<object> Initializers()
    {
        if(Type is EnumType enumType)
        {
            foreach(var variant in enumType.MembersList)
            {
                if(variant.Value is { } value)
                {
                    yield return value;
                }
            }

            yield break;
        }

        if(Type is not ConcreteType concrete)
        {
            yield break;
        }

        foreach(var field in concrete.FieldsList)
        {
            if(field is { Modifiers.IsStatic: true, Initializer: { } initializer })
            {
                yield return initializer;
            }
        }

        foreach(var property in concrete.PropertiesList)
        {
            if(property is { Initializer: { } initializer, Modifiers.IsStatic: true })
            {
                yield return initializer;
            }
        }

        foreach(var constructor in concrete.ConstructorsList)
        {
            if(constructor is { Modifiers.IsStatic: true, Body: { } body })
            {
                yield return body;
            }
        }
    }
}

internal readonly record struct Trigger(MistType Type, bool Precise, IMistType? Named, Scope? Member = null);