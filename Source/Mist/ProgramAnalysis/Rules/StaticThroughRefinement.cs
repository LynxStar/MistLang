using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// The first use that would need the slot's value where a static member is reached through a closing written with a
/// refinement. <see cref="Common.Diagnostics.ProgramAnalysisDiagnostics.StaticThroughRefinement"/> states which uses
/// count (runtime-dependent-values Requirement 10.4), but a call or static storage counts only where it is reached
/// through the declaration's own closing, since any other closing has its own argument for the slot. The backend
/// reaches the per-value holder for every static member of a declaration with a static constructor, and for every
/// computed property, which is why the constructor and, for a computed property, a static initializer are uses too.
/// <see cref="Through"/> names the callee the use sits in.
/// </summary>
internal sealed record RefinementUse(string Uses, string What, string? Through);

internal static class StaticThroughRefinement
{
    public static RefinementUse? Judge(object member, IReadOnlyCollection<TypeParameter> unnamed)
    {
        if(unnamed.Count == 0)
        {
            return null;
        }

        var signature = member switch
        {
            Method method => [.. method.ParametersList.Select(parameter => parameter.Type), method.ReturnType],
            Property property => [property.Type],
            _ => Array.Empty<IMistType>(),
        };

        if(signature.SelectMany(TypeParameterOccurrences.In).FirstOrDefault(unnamed.Contains) is { } named)
        {
            return new RefinementUse("its signature names", named.Name, null);
        }

        if(Implicit(member) is { } run)
        {
            return run;
        }

        var walk = new Walk(unnamed);
        return walk.Member(member, through: null);
    }

    public static IEnumerable<TypeParameter> SlotsInScope(MistType declaration)
    {
        for(var current = declaration; current is not null; current = current.DeclaringType)
        {
            foreach(var parameter in (current as IHasTypeParameters)?.TypeParametersList ?? [])
            {
                if(parameter is { IsDependent: true, IsPack: false })
                {
                    yield return parameter;
                }
            }
        }
    }

    private static RefinementUse? Implicit(object member)
    {
        var (owner, computed) = member switch
        {
            Method method => (method.DeclaringType, false),
            Property property => (property.DeclaringType, !property.HasBackingStorage),
            _ => (null, false),
        };

        if(owner is not ConcreteType declaration)
        {
            return null;
        }

        if(declaration.ConstructorsList.Exists(constructor => constructor.Modifiers.IsStatic))
        {
            return new RefinementUse("it runs the static constructor of", MistType.StripArity(declaration.Name), null);
        }

        var initialized = declaration.FieldsList.Find(field => field is { Modifiers.IsStatic: true, Initializer: not null })?.Name
            ?? declaration.PropertiesList.Find(property => property is { Modifiers.IsStatic: true, HasBackingStorage: true, Initializer: not null })?.Name;

        return computed && initialized is not null ? new RefinementUse("it runs the initializer of", initialized, null) : null;
    }

    private sealed class Walk(IReadOnlyCollection<TypeParameter> unnamed)
    {
        private readonly HashSet<MemberType> declarations = new(unnamed.Select(parameter => parameter.DeclaringType).OfType<MemberType>(), ReferenceEqualityComparer.Instance);

        private readonly HashSet<object> entered = new(ReferenceEqualityComparer.Instance);

        private MistType? scope;

        public RefinementUse? Member(object member, string? through)
        {
            if(!entered.Add(member))
            {
                return null;
            }

            var bodies = member switch
            {
                Method { Body: { } body } => [body],
                Property property => new object?[] { property.Getter?.Body, property.Getter?.ExpressionBody, property.Setter?.Body, property.Setter?.ExpressionBody }.OfType<object>(),
                _ => [],
            };

            var caller = scope;
            scope = member switch
            {
                Method method => method.DeclaringType,
                Property property => property.DeclaringType,
                _ => null,
            };
            var found = bodies.Select(body => Node(body, through)).FirstOrDefault(use => use is not null);
            scope = caller;
            return found;
        }

        private RefinementUse? Node(object node, string? through)
        {
            if(Own(node, through) is { } use)
            {
                return use;
            }

            var children = node switch
            {
                InvocationExpression invocation when Called(invocation) is not null => invocation.Arguments,
                AssignmentExpression assignment when Storage(assignment.Target) is not null => [assignment.Value],
                CompoundAssignmentExpression compound when Storage(compound.Target) is not null => [compound.Value],
                _ => BodyWalker.ChildrenOf(node),
            };

            return children.Select(child => Node(child, through)).FirstOrDefault(found => found is not null);
        }

        private RefinementUse? Own(object node, string? through)
        {
            switch(node)
            {
                case AssignmentExpression { Target: var target } when Storage(target) is { } written:
                    return new RefinementUse("it writes", written, through);

                case CompoundAssignmentExpression { Target: var target } when Storage(target) is { } written:
                    return new RefinementUse("it writes", written, through);

                case TypeReferenceExpression { ReferencedType: TypeParameter read } when unnamed.Contains(read):
                    return new RefinementUse("it reads", read.Name, through);

                case InvocationExpression invocation when Called(invocation) is { } callee:
                    return Member(callee, callee.Name);

                case MemberAccessExpression { Member: PropertyResult { Property: { HasBackingStorage: false } property } } access
                    when Within(property) && property.Modifiers.IsStatic && Open(access.Receiver, property.DeclaringType):
                    return Member(property, property.Name);

                case PropertyReferenceExpression { Property: { HasBackingStorage: false, Modifiers.IsStatic: true } property } when Within(property) && Open(null, property.DeclaringType):
                    return Member(property, property.Name);
            }

            if(Storage(node) is { } storage)
            {
                return new RefinementUse("it reads", storage, through);
            }

            var typed = node switch
            {
                Expression expression => expression.Type,
                Pattern pattern => pattern.NarrowedType,
                LocalDeclarationStatement declaration => declaration.Local.Type,
                _ => null,
            };

            var stated = node is MethodGroupExpression { StatedTypeArguments: { } arguments } ? arguments : [];

            return stated.Prepend(typed).OfType<IMistType>().SelectMany(TypeParameterOccurrences.In).FirstOrDefault(unnamed.Contains) is { } mentioned
                ? new RefinementUse("it reads", mentioned.Name, through)
                : null;
        }

        private Method? Called(InvocationExpression invocation)
        {
            var receiver = invocation.Receiver switch
            {
                MethodGroupExpression group => group.Receiver,
                MemberAccessExpression access => access.Receiver,
                _ => null,
            };

            return invocation.Method is { Modifiers.IsStatic: true } method && method.DeclaringType is { } owner && Inside(owner) && Open(receiver, owner) ? method : null;
        }

        private string? Storage(object node)
        {
            return node switch
            {
                FieldReferenceExpression { Field: { Modifiers.IsStatic: true } field } when Inside(field.DeclaringType) && Open(null, field.DeclaringType) => field.Name,
                PropertyReferenceExpression { Property: { Modifiers.IsStatic: true, HasBackingStorage: true } property } when Within(property) && Open(null, property.DeclaringType) => property.Name,
                MemberAccessExpression { Member: { } member } access when RefinementClosings.HoldsStorage(member) => member switch
                {
                    FieldResult { Field: var field } when Inside(field.DeclaringType) && Open(access.Receiver, field.DeclaringType) => field.Name,
                    PropertyResult { Property: var property } when Within(property) && Open(access.Receiver, property.DeclaringType) => property.Name,
                    _ => null,
                },
                _ => null,
            };
        }

        private bool Within(Property property)
        {
            return Inside(property.DeclaringType);
        }

        private bool Inside(MemberType? type)
        {
            for(var current = type; current is not null; current = current.DeclaringType as MemberType)
            {
                if(declarations.Contains(current))
                {
                    return true;
                }
            }

            return false;
        }

        private bool Open(Expression? receiver, MemberType? owner)
        {
            return receiver switch
            {
                null or ThisExpression => Holder(owner) is not { } holder || !Closes(holder, owner),
                TypeReferenceExpression { ReferencedType: var type } => (type is not ConstructedType constructed || constructed.TypeArguments.Any(IsUnnamed))
                    && !Closes(type, owner),
                _ => false,
            };
        }

        private MistType? Holder(MemberType? owner)
        {
            var holder = scope;
            while(holder is not null && owner is not null && Ancestry.PathTo(holder, owner) is null)
            {
                holder = holder.DeclaringType;
            }

            return holder;
        }

        private bool Closes(IMistType type, MemberType? owner)
        {
            return owner is not null && ((type as ConstructedType)?.Definition ?? type) is MistType start && Ancestry.PathTo(start, owner) is { Count: > 0 }
                && Ancestry.SubstitutionTo(type, owner, interner: null) is { } substitution
                && !SlotsInScope(owner).Any(slot => IsUnnamed(substitution.Apply(slot, interner: null)));
        }

        private bool IsUnnamed(IMistType argument)
        {
            return argument is TypeParameter parameter && unnamed.Contains(parameter);
        }
    }
}