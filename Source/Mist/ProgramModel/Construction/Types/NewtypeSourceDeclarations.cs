using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Types;

internal sealed class NewtypeSourceDeclarations(ScopeResolver resolver)
{
    private readonly HashSet<ConcreteType> findingBase = [];

    public IMistType? Find(TypeReferenceNode reference, Scope scope)
    {
        return reference.SingleTypeRefs.IsEmpty ? Find(reference.First, scope, []) : null;
    }

    public MistType? BaseOf(ConcreteType type)
    {
        if(type.DeclarationNode is not BodyTypeTypeDeclarationNode { TypeBody.BaseList.First: { } written }
            || !findingBase.Add(type))
        {
            return null;
        }

        try
        {
            var found = written.Enclosing is { } enclosing
                ? FindNested(written.Name, enclosing.OuterArgs, enclosing.Nested, written.TypeArgs, type.Scope, [])
                : FindNamed(written.Name, written.TypeArgs, type.Scope, []);
            return found is ConcreteType concrete && concrete.GetType() == type.GetType() ? concrete : null;
        }
        finally
        {
            _ = findingBase.Remove(type);
        }
    }

    private IMistType? Find(SingleTypeRefNode reference, Scope scope, HashSet<TypeAlias> aliases)
    {
        return reference switch
        {
            PrimitiveSingleTypeRefSingleTypeRefNode { ArrayRank: null, Optional: null } keyword => resolver.Resolve(keyword, scope),
            NamedSingleTypeRefSingleTypeRefNode { ArrayRank: null, Optional: null } named
                => FindNamed(named.Name, named.TypeArgs, scope, aliases),
            NestedGenericSingleTypeRefSingleTypeRefNode { ArrayRank: null, Optional: null } nested
                => FindNested(nested.Outer, nested.OuterArgs, nested.Nested, nested.TypeArgs, scope, aliases),
            ParenthesizedTypeRefSingleTypeRefNode
            { ArrayRank: null, Optional: null, Inner.SingleTypeRefs.IsEmpty: true, Inner.First: SpreadSingleTypeRefSingleTypeRefNode }
                => TupleTypeDeclaration,
            ParenthesizedTypeRefSingleTypeRefNode { ArrayRank: null, Optional: null, Inner.SingleTypeRefs.IsEmpty: true } parenthesized
                => Find(parenthesized.Inner.First, scope, aliases),
            TupleSingleTypeRefSingleTypeRefNode => TupleTypeDeclaration,
            _ => null,
        };
    }

    internal static TupleType TupleTypeDeclaration { get; } = new([]);

    private IMistType? FindNamed(QualifiedIdentifierNode name, TypeArgumentListNode? arguments, Scope scope, HashSet<TypeAlias> aliases)
    {
        return Expand(resolver.FindGenericDefinition(QualifiedNameHelper.Build(name), ScopeResolver.GetTypeArgumentArity(arguments), scope), aliases);
    }

    private IMistType? FindNested(
        QualifiedIdentifierNode outer, TypeArgumentListNode outerArgs, QualifiedIdentifierNode nested, TypeArgumentListNode? args,
        Scope scope, HashSet<TypeAlias> aliases)
    {
        var current = FindNamed(outer, outerArgs, scope, aliases);
        var segments = nested.IDENTIFIERs.Insert(0, nested.IDENTIFIER);

        for(var index = 0; index < segments.Length && current is not null; index++)
        {
            var name = segments[index].Lexeme;
            if(index == segments.Length - 1 && args is not null)
            {
                name = ScopeResolver.BuildArityName(name, ScopeResolver.GetTypeArgumentArity(args));
            }

            var request = LookupRequest.Member(name, MemberVisibility.None, null) with { ResolveBase = BaseOf };
            current = TypeMemberLookup.Find(current, request) is TypeResult found ? Expand(found.Type, aliases) : null;
        }

        return current;
    }

    private IMistType? Expand(IMistType? type, HashSet<TypeAlias> aliases)
    {
        if(type is not TypeAlias alias)
        {
            return type;
        }

        if(alias.DeclarationNode.Type is not { RefinableSingleTypeExprs.IsEmpty: true, First.Refinement: null } target
            || !aliases.Add(alias))
        {
            return null;
        }

        try
        {
            return Find(target.First.Type, alias.Scope, aliases);
        }
        finally
        {
            _ = aliases.Remove(alias);
        }
    }
}