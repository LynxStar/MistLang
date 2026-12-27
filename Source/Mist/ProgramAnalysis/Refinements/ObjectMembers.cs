using Mist.ProgramAnalysis.Facts;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Refinements;

/// <summary>
/// What a member's signature promises about the object it is called on: whether its value depends on nothing but that
/// object's own fields, and whether a call can leave another reference to the object behind. A task keeps running after
/// the call that started it returns, so a member that starts one keeps a reference even when it stores none.
/// </summary>
internal static class ObjectMembers
{
    public static object? OwnState(LookupResult? member)
    {
        return member switch
        {
            FieldResult { Field: { Modifiers: { IsStatic: false, IsReadonly: false } } field } when IsCounted(field.Type) => field,
            PropertyResult { Property: { Modifiers.IsStatic: false } property } when IsCounted(property.Type) && !StableMembers.IsStable(member)
                && ReadsOwnState(property, new HashSet<Property>(ReferenceEqualityComparer.Instance)) => property,
            _ => null,
        };
    }

    public static bool IsOwnState(object member)
    {
        return member switch
        {
            Field field => OwnState(new FieldResult(field, field.DeclaringType!, [])) is not null,
            Property property => OwnState(new PropertyResult(property, property.DeclaringType!, [])) is not null,
            _ => false,
        };
    }

    public static bool KeepsPrivate(ThisEscapes escapes, Method method)
    {
        var declaration = method.SourceDeclaration ?? method;
        if(method.Modifiers.IsStatic || method.Modifiers.IsRef || RefStructs.Is(method.ReturnType) || method.ParametersList.Any(LendsRefStruct) || Suspends(declaration))
        {
            return false;
        }

        return (ProjectionLocality.Declared(declaration.Modifiers, declaration.DeclaringType) is { IsLocal: true } or { IsPure: true }
            && !Origins.Shares(method.ReturnType)) || !escapes.Leaks(declaration);
    }

    public static bool KeepsPrivate(ThisEscapes escapes, PropertyAccessor? getter, PropertyAccessor? setter, MemberModifiers owner, IMistType type, MemberType? declaring)
    {
        return !owner.IsRef && !RefStructs.Is(type)
            && KeepsPrivate(escapes, getter, owner, declaring, Origins.Shares(type)) && KeepsPrivate(escapes, setter, owner, declaring, shares: false);
    }

    private static bool KeepsPrivate(ThisEscapes escapes, PropertyAccessor? accessor, MemberModifiers owner, MemberType? declaring, bool shares)
    {
        if(accessor is null || accessor.IsAuto)
        {
            return true;
        }

        return !Suspends(accessor)
            && ((ProjectionLocality.Declared(ReadonlyInference.Declared(accessor, owner), declaring) is { IsLocal: true } or { IsPure: true } && !shares)
                || !escapes.Leaks(accessor));
    }

    public static bool BuildsPrivate(ThisEscapes escapes, NewExpression creation)
    {
        var definition = Requirement.Unrefined(creation.Type) switch
        {
            ConstructedType { Definition: ClassType generic } => generic,
            var plain => plain as ClassType,
        };
        if(definition is null || !creation.Initializer.All(entry => KeepsPrivate(escapes, entry)))
        {
            return false;
        }

        var built = creation.Constructor is { } constructor ? ConstructorSignatures.DeclarationOf(constructor) : definition;
        return !Suspends(built) && !escapes.Leaks(built);
    }

    private static bool KeepsPrivate(ThisEscapes escapes, ObjectInitializerAssignment entry)
    {
        return entry switch
        {
            { IsTargetFailed: true } => false,
            { Add: { DeclaringBlock: null } add } => KeepsPrivate(escapes, add),
            { Member: FieldResult } => true,
            { Member: PropertyResult { Property: { DeclaringBlock: null } property } } =>
                KeepsPrivate(escapes, null, property.Setter, property.Modifiers, property.Type, property.DeclaringType),
            _ => false,
        };
    }

    private static bool LendsRefStruct(Parameter parameter)
    {
        return RefStructs.Is(parameter.Type) && LendingConvention.PassesLocation(parameter);
    }

    private static bool IsCounted(IMistType type)
    {
        return IntegralTypes.Range(type) is not null || Requirement.Unrefined(type).FullyQualifiedName == "Standard.Boolean";
    }

    private static bool ReadsOwnState(Property property, HashSet<Property> reading)
    {
        if(property.Getter is not { } getter || property.Modifiers.IsRef || property.DeclaringType is not ClassType)
        {
            return false;
        }

        if(((object?)getter.Body ?? getter.ExpressionBody) is not { } body)
        {
            var declared = ReadonlyInference.Declared(getter, property.Modifiers);
            return (getter.IsAuto && !property.Modifiers.IsClrProjected) || (property.Modifiers.IsIntrinsic && declared is { IsLocal: true, IsReadonly: true });
        }

        if(!reading.Add(property))
        {
            return false;
        }

        var own = BodyWalker.DescendantsAndSelf(body).All(node => ReadsOwnState(node, reading));
        _ = reading.Remove(property);
        return own;
    }

    private static bool ReadsOwnState(object node, HashSet<Property> reading)
    {
        return node switch
        {
            FieldReferenceExpression { Field: var field } => IsOwnField(field),
            PropertyReferenceExpression { Property: var property } => ReadsOwnState(property, reading),
            MemberAccessExpression { IsConditional: false, Receiver: ThisExpression, Member: FieldResult { Field: var field } } => IsOwnField(field),
            MemberAccessExpression { IsConditional: false, Receiver: ThisExpression, Member: PropertyResult { Property: var property } } => ReadsOwnState(property, reading),
            MemberAccessExpression access => !access.IsConditional && Rules.SlotReads.IsLength(access),
            BinaryExpression { Operator: null or { Modifiers.IsIntrinsic: true } } or UnaryExpression { Operator: null or { Modifiers.IsIntrinsic: true } } => true,
            ImplicitConversionExpression { Operator: null or { Modifiers.IsIntrinsic: true } } => true,
            LiteralExpression or ThisExpression or LocalReferenceExpression { Local: { IsRef: false, Parameter: null } } => true,
            Block or ReturnStatement { IsRef: false } or IfStatement or LocalDeclarationStatement { Local.IsRef: false } => true,
            _ => false,
        };
    }

    private static bool IsOwnField(Field field)
    {
        return !field.Modifiers.IsStatic && !field.Modifiers.IsRef;
    }

    public static bool Suspends(object member)
    {
        var entered = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var pending = new Stack<object>([member]);
        while(pending.TryPop(out var next))
        {
            if(!entered.Add(next))
            {
                continue;
            }

            if(next is Method { Modifiers.IsAsync: true })
            {
                return true;
            }

            foreach(var node in Bodies(next).SelectMany(BodyWalker.DescendantsAndSelf))
            {
                switch(node)
                {
                    case AsyncBlockExpression or AsyncExpression:
                        return true;
                    case InvocationExpression { Method: { } called }:
                        pending.Push(called.SourceDeclaration ?? called);
                        break;
                    case PropertyReferenceExpression { Property: var property }:
                        Push(pending, property.Getter, property.Setter);
                        break;
                    case MemberAccessExpression { Member: PropertyResult { Property: var property } }:
                        Push(pending, property.Getter, property.Setter);
                        break;
                    case IndexExpression { Indexer: { } indexer }:
                        Push(pending, indexer.Getter, indexer.Setter);
                        break;
                }
            }

            if(PurityJudge.ChainedOf(next) is { } chained)
            {
                pending.Push(ConstructorSignatures.DeclarationOf(chained));
            }
        }

        return false;
    }

    private static void Push(Stack<object> pending, params PropertyAccessor?[] accessors)
    {
        foreach(var accessor in accessors.OfType<PropertyAccessor>())
        {
            pending.Push(accessor);
        }
    }

    private static IEnumerable<object> Bodies(object member)
    {
        return member switch
        {
            Constructor constructor => PurityInference.InstanceInitializers(constructor).Concat(constructor.ChainArgumentsList).Prepend<object?>(constructor.Body).OfType<object>(),
            Method method => new object?[] { method.Body }.OfType<object>(),
            ConcreteType type => PurityInference.InstanceInitializers(type),
            PropertyAccessor accessor => new object?[] { accessor.Body, accessor.ExpressionBody }.OfType<object>(),
            _ => [],
        };
    }
}