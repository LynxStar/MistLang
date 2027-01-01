using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.ProgramAnalysis.Rules;

internal sealed class ClosingDependencies
{
    private readonly Dictionary<Scope, List<ClosingUse>> byDeclaration = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<IMistType, IReadOnlyList<ClosingUse>> declarations = new(ReferenceEqualityComparer.Instance);

    private readonly Dictionary<Scope, IReadOnlyList<ClosingUse>> declarationsByMethod = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Scope, IReadOnlySet<TypeParameter>> scopeParameters = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Scope, IReadOnlyList<TypeParameter>> callableParameters = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Scope, IReadOnlyList<TypeParameter>> conditions = new(ReferenceEqualityComparer.Instance);

    public ClosingDependencies(IEnumerable<ClosingUse> uses)
    {
        foreach(var use in uses)
        {
            Index(use);
        }
    }

    public static IEnumerable<ClosingUse> Recorded(
        IEnumerable<TypeClosing> types, IEnumerable<MemberClosing> members, IEnumerable<CompositeApplication> composites, TypeInterner interner)
    {
        return types.Select(type => (ClosingUse)new TypeUse(
                interner.GetOrCreateConstructedType(type.Definition, type.Arguments, type.Enclosing), type.Node, type.BoundIn))
            .Concat(members.Select(member => new CallableUse(member)))
            .Concat(composites.Where(composite => !composite.ThroughAlias && composite.Kind is CompositeKind.Union or CompositeKind.Tuple)
                .Select(composite => new TypeUse(
                    composite.Kind == CompositeKind.Union ? interner.GetOrCreateUnionType(composite.Parts) : interner.GetOrCreateTupleType(composite.Parts),
                    composite.Node, composite.BoundIn)));
    }

    public static IEnumerable<ClosingUse> InBodies(IEnumerable<SourceRoot> bodies)
    {
        foreach(var root in bodies)
        {
            foreach(var (node, boundIn) in root.ScopedNodes())
            {
                switch(node)
                {
                    case Expression expression:
                        yield return new TypeUse(expression.Type, expression.Node, boundIn);
                        break;

                    case Pattern pattern:
                        yield return new TypeUse(pattern.NarrowedType, pattern.Node, boundIn);
                        break;

                    case LocalFunctionStatement { Function.DeclarationNode: { } at } local:
                        foreach(var type in MethodTypes(local.Function))
                        {
                            yield return new TypeUse(type, at, boundIn);
                        }

                        break;
                }
            }
        }
    }

    private IEnumerable<ClosingUse> In(Scope? scope)
    {
        return scope is not null && byDeclaration.TryGetValue(scope, out var uses) ? uses : [];
    }

    public IEnumerable<ClosingUse> OfCallable(Scope? scope)
    {
        if(scope is not null && MethodAt(scope) is { DeclaringType.Modifiers.IsClrProjected: not true } method)
        {
            if(!declarationsByMethod.TryGetValue(scope, out var signature))
            {
                signature = [.. MethodTypes(method).Select(type => new TypeUse(type, method.DeclarationNode, scope))];
                declarationsByMethod.Add(scope, signature);
            }

            return signature.Concat(In(scope));
        }

        return In(scope);
    }

    public IReadOnlyList<ClosingUse> Of(IMistType type)
    {
        if(!declarations.TryGetValue(type, out var uses))
        {
            uses = type is DeclaredType declared and not MemberType { Modifiers.IsClrProjected: true }
                ? [.. Signature(declared), .. In(declared.Scope)]
                : [];
            declarations.Add(type, uses);
        }

        return uses;
    }

    public static MistType? ContainingType(Scope target)
    {
        return LexicalScopes(target).OfType<TypeScope>().FirstOrDefault()?.Type;
    }

    public IReadOnlyList<TypeParameter> CallableParameters(Scope scope)
    {
        if(!callableParameters.TryGetValue(scope, out var parameters))
        {
            var enclosing = ContainingType(scope);
            var lexical = ParametersIn(scope).ToList();
            parameters = lexical.Count > ParametersIn(enclosing?.Scope).Count() ? lexical : [];
            callableParameters.Add(scope, parameters);
        }

        return parameters;
    }

    public IReadOnlySet<TypeParameter> ParametersInScope(Scope? scope)
    {
        if(scope is null)
        {
            return new HashSet<TypeParameter>();
        }

        if(!scopeParameters.TryGetValue(scope, out var parameters))
        {
            parameters = ParametersIn(scope).ToHashSet();
            scopeParameters.Add(scope, parameters);
        }

        return parameters;
    }

    public IReadOnlyList<TypeParameter> ConditionsAround(Scope? scope)
    {
        if(scope is null)
        {
            return [];
        }

        if(!conditions.TryGetValue(scope, out var around))
        {
            around = [.. LexicalScopes(scope).OfType<MemberScope>().SelectMany(member => MethodAt(member)?.EnclosingConditions ?? [])];
            conditions.Add(scope, around);
        }

        return around;
    }

    private static IEnumerable<TypeParameter> ParametersIn(Scope? scope)
    {
        return LexicalScopes(scope).SelectMany(current => current switch
        {
            TypeScope { Type: IHasTypeParameters generic } => generic.TypeParametersList,
            ExtensionScope { Block: { } block } => block.TypeParametersList,
            MemberScope member => MethodAt(member)?.TypeParametersList ?? member.TypeParameters,
            _ => [],
        });
    }

    private static Method? MethodAt(Scope scope)
    {
        return ContainingType(scope) is MemberType owner
            ? owner.EnumerateDelegates().FirstOrDefault(method => ReferenceEquals(method.Scope, scope))
            : null;
    }

    private void Index(ClosingUse use)
    {
        foreach(var scope in LexicalScopes(use.BoundIn))
        {
            if(scope is not (TypeScope or MemberScope or ExtensionScope))
            {
                continue;
            }

            if(!byDeclaration.TryGetValue(scope, out var uses))
            {
                uses = [];
                byDeclaration.Add(scope, uses);
            }

            uses.Add(use);
        }
    }

    private static IEnumerable<Scope> LexicalScopes(Scope? scope)
    {
        for(var current = scope; current is not null; current = current.Parent)
        {
            yield return current;
        }
    }

    private static IEnumerable<ClosingUse> Signature(DeclaredType type)
    {
        var at = Declarations.NodeOf(type);
        if(type is ConcreteType concrete)
        {
            foreach(var slot in InstanceStorage.Of(concrete))
            {
                yield return new TypeUse(slot.Type, slot.DeclarationNode ?? at, concrete.Scope, Slot: slot.Name);
            }

            if(concrete.BaseType is { } parent)
            {
                yield return new TypeUse(parent, at, concrete.Scope, IsBase: true);
            }

            foreach(var field in concrete.FieldsList.Where(field => field.Modifiers.IsStatic))
            {
                yield return new TypeUse(field.Type, field.DeclarationNode ?? at, concrete.Scope);
            }
        }

        if(type is MemberType members)
        {
            var signatures = members.BaseAbstractTypes.Cast<IMistType>()
                .Concat(members.PropertiesList.Select(property => property.Type))
                .Concat(members.IndexersList.SelectMany(indexer => indexer.ParametersList.Select(parameter => parameter.Type).Prepend(indexer.Type)));
            foreach(var signature in signatures)
            {
                yield return new TypeUse(signature, at, type.Scope);
            }

            foreach(var method in members.EnumerateDelegates())
            {
                foreach(var signature in MethodTypes(method))
                {
                    yield return new TypeUse(signature, at, method.Scope);
                }
            }
        }

        if(type is IHasTypeParameters generic)
        {
            foreach(var bound in Bounds(generic.TypeParametersList))
            {
                yield return new TypeUse(bound, at, type.Scope);
            }
        }

        foreach(var application in type.SubstitutionApplications)
        {
            yield return new TypeUse(application.Type, at, type.Scope);
        }

        if((type switch { TypeAlias alias => alias.AliasedType, Newtype newtype => newtype.SourceType, _ => null }) is { } target)
        {
            yield return new TypeUse(target, at, type.Scope);
        }
    }

    private static IEnumerable<IMistType> MethodTypes(Method method)
    {
        return method.ParametersList.Select(parameter => parameter.Type).Prepend(method.ReturnType)
            .Concat(method.ContextBindingsList.Select(binding => binding.ContextType))
            .Concat(Bounds(method.TypeParametersList));
    }

    private static IEnumerable<IMistType> Bounds(IEnumerable<TypeParameter> parameters)
    {
        return parameters.SelectMany(parameter => parameter.ConstraintsList.SelectMany(constraint => constraint switch
        {
            TypeConstraint bound => [bound.ConstraintType],
            ConstructorConstraint constructor => constructor.ParameterTypes,
            _ => [],
        }));
    }
}

internal static class ClosingSurvey
{
    public static IReadOnlyList<MemberClosing> Callables(AnalysisContext context)
    {
        var model = context.Model;
        var uses = ClosingDependencies.Recorded(model.TypeClosings, model.MemberClosings, model.CompositeApplications, model.TypeInterner)
            .Concat(ClosingDependencies.InBodies(context.Bodies)).ToList();
        var calls = new List<MemberClosing>();
        foreach(var _ in new DeclarationClosings(context.Graphs.Clones, new ClosingDependencies(uses), model.TypeInterner)
            .Reach(uses.Where(use => use.Node is { } node && context.IsInSource(node)), calls.Add))
        {
        }

        return calls;
    }

    public static IReadOnlyList<ClosedTypeUse> Of(CloneDerivation clones, ProgramModelClass model, IEnumerable<SourceRoot> bodies, IReadOnlySet<string> sourcePaths)
    {
        var registry = model.ConstructorConstraintClosures;
        var uses = ClosingDependencies.Recorded(registry.TypeClosings, registry.MemberClosings, model.CompositeApplications.Applications, model.TypeInterner)
            .Concat(ClosingDependencies.InBodies(bodies)).ToList();
        var seeds = uses.Where(use => use.Node is { } node
            && DiagnosticHelper.ResolveLocation(node).Location.Path is { } path && sourcePaths.Contains(path));
        return [.. new DeclarationClosings(clones, new ClosingDependencies(uses), model.TypeInterner).Reach(seeds)];
    }
}