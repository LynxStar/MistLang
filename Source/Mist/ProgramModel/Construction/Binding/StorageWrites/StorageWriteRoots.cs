using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding.StorageWrites;

/// <summary>
/// One bound body a member's classification reads; the owner is the type the body was written inside.
/// </summary>
internal readonly record struct StorageWriteRoot(
    object Member, StorageAccess Side, object? Root, MistType? Owner, HashSet<TypeParameter> Scope, object? Chained = null, IMistType? Defaulted = null);

/// <summary>
/// A trial can reach the member whose ordinary binding triggered collection. Only completed
/// members have installed trees the summary can read.
/// </summary>
internal static class StorageWriteRoots
{
    public static IReadOnlyList<StorageWriteRoot> Gather(BuilderContext context, ISet<object> complete)
    {
        return BindingAttempt.Probe(context, () =>
        {
            var roots = new List<StorageWriteRoot>();
            foreach(var type in SourceMemberTypes(context.ProgramModel))
            {
                GatherType(type, context, complete, roots);
            }

            foreach(var block in context.ProgramModel.Namespaces.Values.SelectMany(ns => ns.RegisteredExtensions))
            {
                if(block.DeclarationNode is not null)
                {
                    GatherBlock(block, context, complete, roots);
                }
            }

            return roots;
        });
    }

    private static IEnumerable<MemberType> SourceMemberTypes(Model.ProgramModel model)
    {
        var seen = new HashSet<MistType>(ReferenceEqualityComparer.Instance);
        var pending = new Stack<MistType>(model.TypesByFQN.Values.OfType<MistType>().Where(type => type.Assembly.HasMistSource));

        while(pending.Count > 0)
        {
            var type = pending.Pop();

            if(!seen.Add(type))
            {
                continue;
            }

            foreach(var nested in type.NestedTypes)
            {
                pending.Push(nested);
            }

            if(type is MemberType member)
            {
                yield return member;
            }
        }
    }

    private static HashSet<TypeParameter> ParametersInScope(MistType? type)
    {
        var scope = new HashSet<TypeParameter>(ReferenceEqualityComparer.Instance);

        for(var current = type; current is not null; current = current.DeclaringType)
        {
            if(current is IHasTypeParameters generic)
            {
                scope.UnionWith(generic.TypeParametersList);
            }
        }

        return scope;
    }

    private static void GatherType(MemberType type, BuilderContext context, ISet<object> complete, List<StorageWriteRoot> roots)
    {
        var typeScope = ParametersInScope(type);

        foreach(var method in type.EnumerateDelegates())
        {
            if(method.Body is null || method is CastOperator { ClonesThrough: not null })
            {
                continue;
            }

            var scope = new HashSet<TypeParameter>(typeScope, ReferenceEqualityComparer.Instance);
            scope.UnionWith(method.TypeParametersList);

            if(scope.Count > 0)
            {
                GatherDelegate(method, type, scope, context, complete, roots);
            }
        }

        if(typeScope.Count == 0)
        {
            return;
        }

        foreach(var property in type.PropertiesList)
        {
            GatherAccessors(property, property.Getter, property.Setter, new(property.Type, property.TypeIsFailed), [], property.Modifiers.IsStatic, property, type, typeScope, context, complete, roots);
        }

        foreach(var indexer in type.IndexersList)
        {
            GatherAccessors(indexer, indexer.Getter, indexer.Setter, new(indexer.Type, indexer.TypeIsFailed), indexer.ParametersList, indexer.Modifiers.IsStatic, owningProperty: null, type, typeScope, context, complete, roots);
        }

        if(type is not ConcreteType concrete)
        {
            return;
        }

        List<object> constructions = [.. concrete.ConstructorsList.Where(constructor => !constructor.Modifiers.IsStatic)];
        var injected = InstanceStorage.Of(concrete).Where(slot => slot.Initializer is null).Select(slot => slot.Type).ToList();
        roots.AddRange(constructions.SelectMany(constructor => injected.Select(type => DefaultRoot(constructor, type, concrete, typeScope))));

        if(Defaultability.StatesAZero(concrete))
        {
            constructions.Add(concrete);
            roots.Add(new StorageWriteRoot(concrete, StorageAccess.Read, Root: null, concrete, typeScope, ConstructionCalls.ChainedOf(concrete)));
            roots.AddRange(Defaultability.ZeroSources(concrete).Select(type => DefaultRoot(concrete, type, concrete, typeScope)));
        }

        foreach(var field in concrete.FieldsList.Where(field => !field.Modifiers.IsStatic))
        {
            GatherInitializer(field, field.Initializer, new(field.Type, field.TypeIsFailed), constructions, concrete, typeScope, context, complete, roots);
        }

        foreach(var property in type.PropertiesList.Where(property => !property.Modifiers.IsStatic))
        {
            GatherInitializer(property, property.Initializer, new(property.Type, property.TypeIsFailed), constructions, concrete, typeScope, context, complete, roots);
        }

        // A declared constructor never runs the default block, so its entries are roots of the default alone.
        foreach(var (entry, field, stored) in MemberBinder.DefaultValues(concrete, context.ProgramModel.TypeInterner))
        {
            GatherInitializer(entry, entry.Value, new(stored, field.TypeIsFailed), [concrete], concrete, typeScope, context, complete, roots);
        }
    }

    private static StorageWriteRoot DefaultRoot(object construction, IMistType defaulted, ConcreteType owner, HashSet<TypeParameter> scope)
    {
        return new StorageWriteRoot(construction, StorageAccess.Read, Root: null, owner, scope, Defaulted: defaulted);
    }

    private static void GatherBlock(ExtensionBlock block, BuilderContext context, ISet<object> complete, List<StorageWriteRoot> roots)
    {
        var blockScope = new HashSet<TypeParameter>(block.TypeParametersList, ReferenceEqualityComparer.Instance);

        foreach(var method in block.MethodsList)
        {
            var scope = new HashSet<TypeParameter>(blockScope, ReferenceEqualityComparer.Instance);
            scope.UnionWith(method.TypeParametersList);

            if(method.Body is not null && scope.Count > 0)
            {
                GatherDelegate(method, owner: null, scope, context, complete, roots);
            }
        }

        if(blockScope.Count == 0)
        {
            return;
        }

        foreach(var property in block.PropertiesList)
        {
            GatherAccessors(property, property.Getter, property.Setter, new(property.Type, property.TypeIsFailed), [], property.Modifiers.IsStatic, property, owner: null, blockScope, context, complete, roots, block.Scope);
        }
    }

    private static void GatherDelegate(
        Method method, MistType? owner, HashSet<TypeParameter> scope, BuilderContext context, ISet<object> complete, List<StorageWriteRoot> roots)
    {
        var bound = complete.Contains(method) ? BoundDelegate.Installed(method) : BodyBinder.BindDelegateBody(method, context);
        var chained = method is Constructor { Modifiers.IsStatic: false } constructor
            && bound.Chain is null or { Target: null, Arguments.Count: 0 }
            ? ConstructionCalls.ImplicitlyChained(constructor)
            : bound.Chain?.Target;
        roots.Add(new StorageWriteRoot(method, StorageAccess.Read, bound.Body, owner, scope, chained));

        if(bound.Chain is { } chain)
        {
            roots.AddRange(chain.Arguments.Select(argument => new StorageWriteRoot(method, StorageAccess.Read, argument, owner, scope)));
        }
    }

    /// <summary>
    /// An instance initializer runs in every instance constructor, so its tree is a root of each. It also runs in
    /// the type's default, which is what the implicit constructor returns and has no member to key, so the
    /// root is keyed by the type itself -- the callee <see cref="StorageEffects"/> gives a default and a
    /// construction that selected no constructor.
    /// </summary>
    private static void GatherInitializer(
        object member,
        Expression? parked,
        TypeResolution memberType,
        IReadOnlyList<object> constructions,
        ConcreteType owner,
        HashSet<TypeParameter> scope,
        BuilderContext context,
        ISet<object> complete,
        List<StorageWriteRoot> roots)
    {
        if(parked is null)
        {
            return;
        }

        var bound = complete.Contains(member) ? parked : BodyBinder.BindInitializer(parked, memberType.Type, owner.Scope, context, memberType.IsFailed);

        if(bound is null)
        {
            return;
        }

        roots.AddRange(constructions.Select(construction => new StorageWriteRoot(construction, StorageAccess.Read, bound, owner, scope)));
    }

    private static void GatherAccessors(
        object member,
        PropertyAccessor? getter,
        PropertyAccessor? setter,
        TypeResolution valueType,
        IReadOnlyList<Parameter> parameters,
        bool isStatic,
        Property? owningProperty,
        MemberType? owner,
        HashSet<TypeParameter> scope,
        BuilderContext context,
        ISet<object> complete,
        List<StorageWriteRoot> roots,
        Scope? blockScope = null)
    {
        var (read, write) = complete.Contains(member)
            ? (BoundAccessor.Installed(getter), BoundAccessor.Installed(setter))
            : BodyBinder.BindAccessorBodies(getter, setter, valueType, parameters, isStatic, owningProperty, blockScope ?? owner!.Scope, context);

        addRoot(StorageAccess.Read, read);
        addRoot(StorageAccess.Write, write);

        void addRoot(StorageAccess side, BoundAccessor? accessor)
        {
            if((accessor?.Body ?? (object?)accessor?.ExpressionBody) is { } root)
            {
                roots.Add(new StorageWriteRoot(member, side, root, owner, scope));
            }
        }
    }
}