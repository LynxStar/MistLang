using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding.StorageWrites;

/// <summary>
/// One bound body a member's classification reads; the owner is the type the body was written inside.
/// </summary>
internal readonly record struct StorageWriteRoot(
    object Member, StorageAccess Side, object? Root, MistType? Owner, HashSet<TypeParameter> Scope, object? Chained = null, IMistType? Defaulted = null);

/// <summary>
/// Every body a type parameter is in scope of, across the compilation's Mist source, as trees. A
/// member the binder has finished is read as it stands; one it has not reached, or is in the middle
/// of, is bound here in a trial whose diagnostics are withheld, whose registry records are discarded,
/// and whose trees are detached before the member's slots are restored -- the real binding fills them
/// later, and must find them as it would have.
/// </summary>
internal static class StorageWriteRoots
{
    public static IReadOnlyList<StorageWriteRoot> Gather(BuilderContext context, ISet<object> complete)
    {
        var roots = new List<StorageWriteRoot>();

        context.Diagnostics.Withhold(() => context.ProgramModel.Discarding(() =>
        {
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

            return 0;
        })).Discard();

        return roots;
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
            roots.Add(new StorageWriteRoot(concrete, StorageAccess.Read, Root: null, concrete, typeScope, PurityJudge.ChainedOf(concrete)));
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
        if(complete.Contains(method))
        {
            AddDelegateRoots(method, method.Body!, owner, scope, roots);
            return;
        }

        var body = method.Body!;
        var statements = body.Statements;
        var constructor = method as Constructor;
        (Expression[] Arguments, Constructor? Target, IReadOnlyList<IMistType>? ParameterTypes, IReadOnlyList<IMistType>? ContextTypes, IReadOnlyList<bool> WrittenRef)? chain =
            constructor is null ? null : ResetChainForTrial(constructor);

        try
        {
            BodyBinder.BindDelegate(method, context);
            AddDelegateRoots(method, new Block(body.Node) { Statements = body.Statements }, owner, scope, roots);
        }
        finally
        {
            body.Statements = statements;

            if(constructor is not null && chain is { } saved)
            {
                constructor.ChainArgumentsList.Clear();
                constructor.ChainArgumentsList.AddRange(saved.Arguments);
                constructor.ChainedConstructor = saved.Target;
                constructor.ChainParameterTypes = saved.ParameterTypes;
                constructor.ChainContextTypes = saved.ContextTypes;
                constructor.ChainWrittenRef = saved.WrittenRef;
            }
        }
    }

    private static (Expression[] Arguments, Constructor? Target, IReadOnlyList<IMistType>? ParameterTypes, IReadOnlyList<IMistType>? ContextTypes, IReadOnlyList<bool> WrittenRef) ResetChainForTrial(Constructor constructor)
    {
        var saved = (constructor.ChainArgumentsList.ToArray(), constructor.ChainedConstructor, constructor.ChainParameterTypes, constructor.ChainContextTypes, constructor.ChainWrittenRef);
        constructor.ChainArgumentsList.Clear();
        constructor.ChainedConstructor = null;
        constructor.ChainParameterTypes = null;
        constructor.ChainContextTypes = null;
        constructor.ChainWrittenRef = [];
        return saved;
    }

    private static void AddDelegateRoots(
        Method method, Block body, MistType? owner, HashSet<TypeParameter> scope, List<StorageWriteRoot> roots)
    {
        var constructor = method as Constructor;
        roots.Add(new StorageWriteRoot(method, StorageAccess.Read, body, owner, scope, ChainOf(constructor)));

        if(constructor is not null)
        {
            roots.AddRange(constructor.ChainArgumentsList.Select(argument => new StorageWriteRoot(method, StorageAccess.Read, argument, owner, scope)));
        }
    }

    private static object? ChainOf(Constructor? constructor)
    {
        return constructor is { ChainedConstructor: null, ChainArgumentsList.Count: 0, Modifiers.IsStatic: false }
            ? PurityJudge.ChainedOf(constructor)
            : constructor?.ChainedConstructor;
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
        if(complete.Contains(member))
        {
            Add(member, StorageAccess.Read, getter, owner, scope, roots);
            Add(member, StorageAccess.Write, setter, owner, scope, roots);
            return;
        }

        var saved = (Snapshot(getter), Snapshot(setter));

        BodyBinder.BindAccessors(getter, setter, valueType, parameters, isStatic, owningProperty, blockScope ?? owner!.Scope, context);

        AddDetached(member, StorageAccess.Read, getter, owner, scope, roots);
        AddDetached(member, StorageAccess.Write, setter, owner, scope, roots);

        Restore(getter, saved.Item1);
        Restore(setter, saved.Item2);
    }

    private static void Add(object member, StorageAccess side, PropertyAccessor? accessor, MistType? owner, HashSet<TypeParameter> scope, List<StorageWriteRoot> roots)
    {
        if(accessor is { IsAuto: false } && (accessor.Body ?? (object?)accessor.ExpressionBody) is { } root)
        {
            roots.Add(new StorageWriteRoot(member, side, root, owner, scope));
        }
    }

    private static void AddDetached(object member, StorageAccess side, PropertyAccessor? accessor, MistType? owner, HashSet<TypeParameter> scope, List<StorageWriteRoot> roots)
    {
        if(accessor is not { IsAuto: false })
        {
            return;
        }

        object? root = accessor.Body is { } body ? new Block(body.Node) { Statements = body.Statements } : accessor.ExpressionBody;

        if(root is not null)
        {
            roots.Add(new StorageWriteRoot(member, side, root, owner, scope));
        }
    }

    private static (IReadOnlyList<Statement>? Statements, Expression? ExpressionBody) Snapshot(PropertyAccessor? accessor)
    {
        return (accessor?.Body?.Statements, accessor?.ExpressionBody);
    }

    private static void Restore(PropertyAccessor? accessor, (IReadOnlyList<Statement>? Statements, Expression? ExpressionBody) saved)
    {
        if(accessor is null)
        {
            return;
        }

        if(accessor.Body is { } body && saved.Statements is { } statements)
        {
            body.Statements = statements;
        }

        accessor.ExpressionBody = saved.ExpressionBody;
    }
}