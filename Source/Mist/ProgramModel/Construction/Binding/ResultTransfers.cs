using Mist.ProgramAnalysis;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal static class ResultTransfers
{
    public static Expression? Source(Expression expression)
    {
        return expression switch
        {
            ElementReadExpression { OwnershipSource: { } owner } => owner,
            ResultIdentityExpression identity => identity.Operand,
            ResultConstructionExpression construction => construction.Payload,
            ResultPropagationExpression propagation => propagation.Operand,
            NewExpression { Arguments: [var payload] } created when ResultTypes.Projection(created.Type) is not null => payload,
            MemberAccessExpression { MemberName: "Payload", Receiver: var receiver } when ResultTypes.Projection(receiver.Type) is not null => receiver,
            MemberAccessExpression { MemberName: "Value", Receiver: var result } when ResultTypes.Of(result.Type) is not null => result,
            InvocationExpression { Arguments: [var payload], Method: { Name: "Success" or "Failure", DeclaringType: { } declaring } } when ResultTypes.IsResult(declaring) => payload,
            InvocationExpression call when Projected(call) is { } payload => payload,
            _ => null,
        };
    }

    public static Expression? Projected(Expression expression)
    {
        return expression is InvocationExpression { Receiver: MemberAccessExpression access, Method: { } method } call
            && ResultTypes.Projection(call.Type) is not null && IsProjection(method) ? access.Receiver : null;
    }

    /// <summary>
    /// The parameter may stand for an owned payload because the projection call never runs on one: converted to a
    /// Result, <see cref="ResultTypes.Construct(Expression, ResultCase, TypeInterner, ValueTuple{Scope, BuilderContext}?)"/>
    /// builds from the receiver, and left unconverted, the call still hands an owned receiver to an ordinary parameter,
    /// which ownership refuses.
    /// </summary>
    public static bool Projects(TypeParameter parameter)
    {
        return parameter.Scope is ExtensionScope { Block.MethodsList: { Count: > 0 } methods } && methods.TrueForAll(IsProjection);
    }

    private static bool IsProjection(Method method)
    {
        return method.Name is "AsSuccess" or "AsFailure" && ResultTypes.Projection(method.ReturnType) is not null && StandardProjection(method);
    }

    private static bool StandardProjection(Method method)
    {
        for(var scope = method.DeclaringBlock?.Scope; scope is not null; scope = scope.Parent)
        {
            if(scope is AssemblyScope assembly)
            {
                return assembly.Assembly.Kind == MistAssemblyKind.Standard;
            }
        }

        return false;
    }

    public static SubstructuralDiscipline Discipline(IMistType type)
    {
        if(ClassType.DisciplineArgument(type) is { } argument)
        {
            return OwnedTypes.DisciplineOf(argument);
        }

        var payloads = Payloads(type);
        if(payloads.Count > 0)
        {
            return UnionMembers.Strictest(payloads.Select(Member));
        }

        if(UnionMembers.Of(type) is { } members)
        {
            return UnionMembers.Strictest(members.Select(Member));
        }

        return (type is ConstructedType constructed ? constructed.Definition : type) is ConcreteType concrete
            ? concrete.Discipline
            : SubstructuralDiscipline.None;
    }

    private static SubstructuralDiscipline Member(IMistType member)
    {
        return member is TypeParameter parameter ? Constrained(parameter) : Discipline(member);
    }

    private static SubstructuralDiscipline Constrained(TypeParameter parameter)
    {
        return parameter.ConstraintsList.OfType<KeywordConstraint>().Select(constraint => constraint.Kind switch
        {
            TypeParameterConstraintKind.Linear => SubstructuralDiscipline.Linear,
            TypeParameterConstraintKind.Affine => SubstructuralDiscipline.Affine,
            TypeParameterConstraintKind.Relevant => SubstructuralDiscipline.Relevant,
            _ => SubstructuralDiscipline.None,
        }).FirstOrDefault(discipline => discipline != SubstructuralDiscipline.None);
    }

    public static bool IsOwned(Expression expression)
    {
        return expression is LocalReferenceExpression { Local.Ownership: OwnershipKind.Owned }
            || (expression is LocalReferenceExpression { Local: { Ownership: OwnershipKind.Unrestricted, IsRef: false } local }
                && Payloads(local.Type).Count > 0 && Discipline(local.Type) is SubstructuralDiscipline.Linear or SubstructuralDiscipline.Affine)
            || (Source(expression) is { } source && IsOwned(source))
            || expression is InvocationExpression { Method.Modifiers.IsOwned: true } or InvocationExpression { Method.ReturnOwnership: OwnershipKind.Owned };
    }

    public static IReadOnlyList<IMistType> Payloads(IMistType type)
    {
        if(ResultTypes.Of(type) is { } result)
        {
            return [result.Success, result.Error];
        }

        if(ResultTypes.Projection(type) is { } projection)
        {
            return [projection.Payload];
        }

        return [];
    }
}