using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Types;

internal sealed class NewtypeSourceDeclarations(BuilderContext context)
{
    private readonly HashSet<ConcreteType> findingBase = [];
    private readonly HashSet<TypeAlias> findingAlias = [];

    public void Discover(Action discover)
    {
        var resolver = context.Resolver;
        var previousBase = resolver.ResolveBase;
        var previousAlias = resolver.AliasTarget;
        resolver.ResolveBase = BaseOf;
        resolver.AliasTarget = AliasTarget;

        try
        {
            // A construction interned during discovery can still name a placeholder that this pass replaces.
            context.ProgramModel.Discarding(() => context.Diagnostics.Withhold(discover), isolateTypes: true).Discard();
        }
        finally
        {
            resolver.ResolveBase = previousBase;
            resolver.AliasTarget = previousAlias;
        }
    }

    public IMistType Find(TypeReferenceNode reference, Scope scope)
    {
        return Definition(context.Resolver.Resolve(reference, scope));
    }

    private MistType? BaseOf(ConcreteType type)
    {
        if(type.DeclarationNode is not BodyTypeTypeDeclarationNode { TypeBody.BaseList.First: { } written }
            || !findingBase.Add(type))
        {
            return null;
        }

        try
        {
            var resolver = context.Resolver;
            var found = written.Enclosing is { } enclosing
                ? resolver.ResolveNestedGeneric(written.Name, enclosing.OuterArgs, enclosing.Nested, written.TypeArgs, type.Scope, written)
                : resolver.ResolveNamed(written.Name, written.TypeArgs, type.Scope, written);
            return Definition(found) is ConcreteType concrete && concrete.GetType() == type.GetType() ? found as MistType : null;
        }
        finally
        {
            _ = findingBase.Remove(type);
        }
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
            return context.Resolver.Resolve(target.First.Type, alias.Scope);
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