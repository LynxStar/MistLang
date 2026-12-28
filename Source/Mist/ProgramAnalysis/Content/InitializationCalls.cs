using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Content;

internal static class InitializationCalls
{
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

            case NewExpression allocation when ConstructionCalls.ConstructorOf(allocation) is not null:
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

            case Expression when AppliedOperator.Of(node)?.Method is { DeclaringType: { } declaring } method:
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

    private static IMistType? Named(Expression? receiver)
    {
        return receiver is TypeReferenceExpression reference ? reference.ReferencedType : null;
    }

    private static IEnumerable<MistType> Chain(IMistType type)
    {
        for(var built = PurityJudge.DefinitionOf(type) as ConcreteType; built is not null; built = built.BaseType is { } baseType ? PurityJudge.DefinitionOf(baseType) as ConcreteType : null)
        {
            yield return built;
        }
    }
}