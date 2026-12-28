using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Types;

internal sealed class NewtypeSourceDeclarations
{
    private readonly BuilderContext context;
    private readonly ScopeResolver resolver;
    private readonly HashSet<MistType> findingBase = [];
    private readonly HashSet<MistType> findingSource = [];
    private readonly HashSet<TypeAlias> findingAlias = [];

    public NewtypeSourceDeclarations(BuilderContext context)
    {
        this.context = context;
        // Probe misses must not mark the requesting signature as failed.
        resolver = new ScopeResolver(context)
        {
            ResolveBase = BaseOf,
            AliasTarget = AliasTarget,
        };
    }

    public void Discover(Action discover)
    {
        // A construction interned during discovery can still name a placeholder that this pass replaces.
        _ = BindingAttempt.Probe(context, () =>
        {
            discover();
            return 0;
        }, isolateTypes: true);
    }

    public IMistType Find(TypeReferenceNode reference, Scope scope)
    {
        return Definition(resolver.Resolve(reference, scope));
    }

    public MistType? ResolveBase(MistType type)
    {
        if(type is not ConcreteType { DeclarationNode: BodyTypeTypeDeclarationNode { TypeBody.BaseList: not null } declaration } concrete)
        {
            return null;
        }

        if(concrete.CloneSource is null)
        {
            context.Bases.Resolve(declaration, concrete);
            return concrete.BaseType;
        }

        MistType? found = null;
        Discover(() => found = BaseOf(concrete));
        return found;
    }

    private MistType? BaseOf(MistType type)
    {
        if(!findingBase.Add(type))
        {
            return null;
        }

        try
        {
            return type is ConcreteType { CloneSource: null } concrete
                ? FindBase(concrete, concrete.Scope)
                : FindCloneBase(type);
        }
        finally
        {
            _ = findingBase.Remove(type);
        }
    }

    private MistType? FindCloneBase(MistType clone)
    {
        var root = RootSource(clone);
        if(Definition(root) is not ConcreteType source
            || source.DeclarationNode is not BodyTypeTypeDeclarationNode { TypeBody.BaseList: not null })
        {
            return null;
        }

        var interner = context.ProgramModel.TypeInterner;
        var parameters = ((IHasTypeParameters)clone).TypeParametersList;
        var scope = new CloneScope(source.Scope.Parent, source, DeclarationScope(clone))
        {
            Clone = clone as ConcreteType,
            Itself = parameters.Count == 0 ? clone : interner.GetOrCreateConstructedType(clone, parameters),
        };
        scope.BindRoot(root);
        return FindBase(source, scope);
    }

    private MistType? FindBase(ConcreteType owner, Scope scope)
    {
        if(owner.DeclarationNode is not BodyTypeTypeDeclarationNode { TypeBody.BaseList.First: { } written })
        {
            return null;
        }

        var found = written.Enclosing is { } enclosing
            ? resolver.ResolveNestedGeneric(written.Name, enclosing.OuterArgs, enclosing.Nested, written.TypeArgs, scope, written, written.Continuation)
            : resolver.ResolveNamed(written.Name, written.TypeArgs, scope, written);
        var definition = Definition(found);
        if(definition is Newtype)
        {
            definition = Definition(RootSource(found));
        }

        return definition.GetType() == owner.GetType() ? (MistType)found : null;
    }

    private IMistType RootSource(IMistType type)
    {
        var definition = Definition(type);
        var declaration = definition switch
        {
            Newtype pending => pending.DeclarationNode,
            ConcreteType clone => clone.NewtypeDeclaration,
            _ => null,
        };
        if(declaration is null || definition is not MistType nominal)
        {
            return type;
        }

        if(!findingSource.Add(nominal))
        {
            return ErrorType.Instance;
        }

        try
        {
            var source = (nominal as ConcreteType)?.CloneSourceType
                ?? resolver.Resolve(declaration.SourceType, DeclarationScope(nominal));
            var root = RootSource(source);
            return TypeSubstitution.ForReceiver(type as ConstructedType).Apply(root, context.ProgramModel.TypeInterner);
        }
        finally
        {
            _ = findingSource.Remove(nominal);
        }
    }

    private static Scope DeclarationScope(MistType type)
    {
        return type.Scope.Parent is CloneScope clone ? clone.Declaration : type.Scope;
    }

    private IMistType AliasTarget(TypeAlias alias)
    {
        if(alias.DeclarationNode.Type is not { RefinableSingleTypeExprs.IsEmpty: true, First.Refinement: null } target
            || !findingAlias.Add(alias))
        {
            return ErrorType.Instance;
        }

        try
        {
            return resolver.Resolve(target.First.Type, alias.Scope);
        }
        finally
        {
            _ = findingAlias.Remove(alias);
        }
    }

    private static IMistType Definition(IMistType type)
    {
        return (type as ConstructedType)?.Definition ?? type;
    }
}