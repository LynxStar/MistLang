using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Types;

/// <summary>
/// Replaces each newtype over a class or struct declared in Mist with its renamed clone (newtypes spec
/// Requirement 3.2), between registration and the first resolved signature. Registration cannot build
/// the clone, because a clone's kind is its source's and the source is only a name until every file is
/// registered; and anything later would leave signatures already holding the placeholder.
/// </summary>
internal static class NewtypeCloner
{
    public static void CloneAll(BuilderContext context)
    {
        var clones = new Dictionary<Newtype, DeclaredType?>();
        var placeholders = context.ProgramModel.TypesByFQN.Values
            .OfType<Newtype>()
            .Where(newtype => newtype.Assembly.HasMistSource)
            .ToList();

        var sources = NewtypeSourceDeclarations.ForDiscovery(context);
        foreach(var newtype in placeholders)
        {
            _ = Clone(newtype, context.ProgramModel, sources, clones);
        }
    }

    public static void BindSources(IEnumerable<ConcreteType> clones, BuilderContext context)
    {
        var roots = new Dictionary<ConcreteType, IMistType>();

        foreach(var clone in clones)
        {
            _ = BindSource(clone, context, roots);
        }
    }

    internal static Action BuildSignatures(
        IReadOnlyList<ConcreteType> clones, ConcreteTypeBuilder concreteTypeBuilder, BuilderContext context)
    {
        var cloneAttributes = new Dictionary<ConcreteType, Action>();
        CloneDiagnostics.Run(clones,
            clone => cloneAttributes.Add(clone, context.Attributes.Defer(() => concreteTypeBuilder.Build(clone))),
            context.Diagnostics);

        return () => CloneDiagnostics.Run(clones, clone => cloneAttributes[clone](), context.Diagnostics);
    }

    private static IMistType BindSource(ConcreteType clone, BuilderContext context, Dictionary<ConcreteType, IMistType> roots)
    {
        if(roots.TryGetValue(clone, out var known))
        {
            return known;
        }

        roots[clone] = ErrorType.Instance;

        var scope = (CloneScope)clone.Scope.Parent!;
        var interner = context.ProgramModel.TypeInterner;
        scope.Itself = clone.TypeParametersList.Count == 0 ? clone : interner.GetOrCreateConstructedType(clone, clone.TypeParametersList);

        var source = context.ProgramModel.ConstructorConstraintClosures.BindSubstitutionTarget(
            clone, scope.Declaration, target: null, () => context.Resolver.Resolve(clone.NewtypeDeclaration!.SourceType, scope.Declaration));
        var root = source switch
        {
            ConcreteType { CloneSource: not null } other when !ReferenceEquals(other, clone) => BindSource(other, context, roots),
            ConstructedType { Definition: ConcreteType { CloneSource: not null } other } constructed
                => TypeSubstitution.ForReceiver(constructed).Apply(BindSource(other, context, roots), interner),
            _ => source,
        };

        clone.CloneSourceType = source;
        scope.BindRoot(root);
        roots[clone] = root;

        return root;
    }

    internal static DeclaredType? Clone(
        Newtype newtype, Model.ProgramModel model, NewtypeSourceDeclarations sources,
        Dictionary<Newtype, DeclaredType?> clones)
    {
        if(clones.TryGetValue(newtype, out var known))
        {
            return known;
        }

        // A recursive lookup sees an unfinished declaration as uncloneable until the source chain closes.
        clones[newtype] = null;
        var source = sources.Find(newtype.DeclarationNode.SourceType, newtype.Scope);
        if(source is Newtype other)
        {
            source = Clone(other, model, sources, clones);
        }

        DeclaredType? clone = source switch
        {
            EnumType { DeclarationNode.Packed: not null } flags => ReplaceEnum(newtype, flags, model),
            ITupleType or TupleNewtype => Replace(newtype,
                new TupleNewtype(newtype.Name, newtype.NamespaceName, newtype.Scope.Parent, newtype.DeclaringType),
                model),
            ConcreteType { CloneSource: { } root } => Replace(newtype, CreateClone(newtype, root), model),
            ConcreteType { DeclarationNode: BodyTypeTypeDeclarationNode body } concrete
                when Cloneable(body) => Replace(newtype, CreateClone(newtype, concrete), model),
            _ => null,
        };

        clones[newtype] = clone;
        return clone;
    }

    /// <summary>
    /// An intrinsic source is cloned only when it is readonly, so that its clone is a copyable wrapper
    /// around one backing value (newtypes spec Requirement 5.2); an intrinsic with state of its own to
    /// share, Console or a Task, is left for the newtype builder to refuse. So is a source with a member its
    /// target supplies (standard-library Requirement 5.16), which a clone could not be given.
    /// </summary>
    internal static bool Cloneable(BodyTypeTypeDeclarationNode source)
    {
        var modifiers = source.TypeBody.Modifiers;

        return IsIntrinsic(modifiers)
            ? modifiers.Any(modifier => modifier is ReadonlyModifierModifierNode or PureModifierModifierNode)
            : !source.TypeBody.Members.OfType<MethodMemberMemberDeclarationNode>().Any(member => IsIntrinsic(member.Method.Modifiers));
    }

    private static bool IsIntrinsic(IEnumerable<ModifierNode> modifiers)
    {
        return modifiers.Any(modifier => modifier is IntrinsicModifierModifierNode);
    }

    /// <summary>
    /// Read off each newtype declaration along the clone chain rather than off the immediate source clone's
    /// modifiers, which clones build in no particular order. Only <c>readonly</c> reaches a clone: the other
    /// promises are a placement error on a newtype (purity spec, Deferred 2).
    /// </summary>
    internal static bool DeclaresReadonly(ConcreteType clone)
    {
        for(var current = clone; current?.NewtypeDeclaration is { } declaration; current = SourceClone(current))
        {
            if(declaration.Modifiers.Any(modifier => modifier is ReadonlyModifierModifierNode))
            {
                return true;
            }
        }

        return false;
    }

    private static ConcreteType? SourceClone(ConcreteType clone)
    {
        return clone.CloneSourceType switch
        {
            ConcreteType { CloneSource: not null } source => source,
            ConstructedType { Definition: ConcreteType { CloneSource: not null } source } => source,
            _ => null,
        };
    }

    private static ConcreteType CreateClone(Newtype newtype, ConcreteType source)
    {
        var scope = new CloneScope(source.Scope.Parent, source, newtype.Scope);
        ConcreteType clone = source is StructType
            ? new StructType(newtype.Name, newtype.NamespaceName, scope, newtype.DeclaringType, source.DeclarationNode)
            : new ClassType(newtype.Name, newtype.NamespaceName, scope, newtype.DeclaringType, source.DeclarationNode);

        scope.Clone = clone;
        clone.CloneSource = source;
        return clone;
    }

    private static ConcreteType Replace(Newtype newtype, ConcreteType clone, Model.ProgramModel programModel)
    {
        clone.NewtypeDeclaration = newtype.DeclarationNode;
        clone.Assembly = newtype.Assembly;
        clone.TypeParametersList.AddRange(newtype.TypeParametersList);

        ReplaceRegistered(newtype, clone, programModel);
        return clone;
    }

    private static EnumType ReplaceEnum(Newtype newtype, EnumType source, Model.ProgramModel programModel)
    {
        var clone = new EnumType(newtype.Name, newtype.NamespaceName, newtype.Scope.Parent, newtype.DeclaringType, source.DeclarationNode)
        {
            Assembly = newtype.Assembly,
            PackedSource = source,
            NewtypeDeclaration = newtype.DeclarationNode,
            WhyNotAmbient = source.WhyNotAmbient,
            AmbientBase = source.AmbientBase,
            OfferAmbient = source.OfferAmbient,
        };
        clone.TypeParametersList.AddRange(newtype.TypeParametersList);
        clone.OfferAmbient?.Invoke(clone);
        ReplaceRegistered(newtype, clone, programModel);
        return clone;
    }

    private static void ReplaceRegistered(Newtype newtype, DeclaredType clone, Model.ProgramModel programModel)
    {
        programModel.ReplaceType(newtype, clone);

        if(newtype.DeclaringType is { } declaring)
        {
            declaring.NestedTypes[declaring.NestedTypes.IndexOf(newtype)] = clone;
        }

        for(var scope = newtype.Scope.Parent; scope is not null; scope = scope.Parent)
        {
            if(scope is FileScope file)
            {
                file.ReplaceTopLevelType(newtype, clone);
                break;
            }
        }

        foreach(var unit in newtype.Assembly.CompilationUnits)
        {
            if(unit.Types.IndexOf(newtype) is var index and >= 0)
            {
                unit.Types[index] = clone;
            }
        }
    }
}