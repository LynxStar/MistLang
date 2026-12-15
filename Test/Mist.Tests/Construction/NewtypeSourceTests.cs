using Mist.Generated;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.BindingFragments;

namespace Mist.Tests.Construction;

[Trait("Tier", "2")]
public sealed class NewtypeSourceTests
{
    [Fact]
    public void AnAliasAndAConstructedQualifierReachTheGenericLeaf()
    {
        var fragments = new BindingFragments();
        var outer = new ClassType("Outer<>", "Probe", fragments.Types, null, Body("Outer"));
        AddParameter(outer, "T");
        fragments.Register(outer);
        var middle = new ClassType("Middle", "Probe", outer.Scope, outer, Body("Middle"));
        outer.NestedTypes.Add(middle);
        var inner = new ClassType("Inner<>", "Probe", middle.Scope, middle, Body("Inner"));
        middle.NestedTypes.Add(inner);
        AddParameter(inner, "U");

        var alias = Alias("Alias", "Outer", fragments.Types, null, TypeArguments("T"));
        alias.TypeParametersList.Add(new TypeParameter("T", 0, alias.Scope, alias));
        fragments.Register(alias);

        var path = new QualifiedIdentifierNode { IDENTIFIER = Token("Middle"), IDENTIFIERs = [Token("Inner")] };
        var source = new TypeReferenceNode
        {
            First = new NestedGenericSingleTypeRefSingleTypeRefNode
            {
                Outer = Name("Alias"),
                OuterArgs = TypeArguments("Int32"),
                Nested = path,
                TypeArgs = TypeArguments("String"),
            },
        };

        var discovery = new NewtypeSourceDeclarations(fragments.Builder.Resolver);
        Assert.Same(inner, discovery.Find(source, fragments.Types));
    }

    [Fact]
    public void AnInheritedAliasIsDiscoveredBeforeTheBaseLinkIsBound()
    {
        var fragments = new BindingFragments();
        var parent = new ClassType("Base", "Probe", fragments.Types, null, Body("Base"));
        fragments.Register(parent);
        var point = new StructType("Point", "Probe", parent.Scope, parent, Body("Point"));
        parent.NestedTypes.Add(point);
        parent.NestedTypes.Add(Alias("Inherited", "Point", parent.Scope, parent));

        var child = new ClassType("Derived", "Probe", fragments.Types, null, Body("Derived", "Base"));
        var nested = new ClassType("Nested", "Probe", child.Scope, child, Body("Nested"));
        var discovery = new NewtypeSourceDeclarations(fragments.Builder.Resolver);
        fragments.Builder.Resolver.ResolveBase = discovery.BaseOf;

        Assert.Same(point, discovery.Find(TypeName("Inherited"), nested.Scope));
        Assert.Null(child.BaseType);
    }

    private static BodyTypeTypeDeclarationNode Body(string name, string? baseName = null)
    {
        var body = new TypeBodyDeclarationNode { Name = Token(name), Keyword = new ClassKeywordTypeKeywordNode() };
        if(baseName is not null)
        {
            var baseList = new BaseListNode { First = new BaseTypeRefNode { Name = Name(baseName) } };
            body.BaseClause = baseList;
            body.BaseList = baseList;
        }

        return new BodyTypeTypeDeclarationNode { TypeBody = body };
    }

    private static TypeAlias Alias(string name, string target, Scope scope, MistType? declaringType, TypeArgumentListNode? arguments = null)
    {
        var declaration = new TypeAliasDeclarationNode
        {
            Type = new RefinableTypeExpressionNode
            {
                First = new RefinableSingleTypeExprNode
                {
                    Type = new NamedSingleTypeRefSingleTypeRefNode { Name = Name(target), TypeArgs = arguments },
                },
            },
        };
        return new TypeAlias(arguments is null ? name : $"{name}<>", "Probe", scope, declaringType, declaration);
    }

    private static void AddParameter(MemberType owner, string name)
    {
        owner.TypeParametersList.Add(new TypeParameter(name, owner.TypeParametersList.Count, owner.Scope, owner));
    }
}