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

        var discovery = new NewtypeSourceDeclarations(fragments.Builder);
        discovery.Discover(() => Assert.Same(inner, discovery.Find(source, fragments.Types)));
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
        var discovery = new NewtypeSourceDeclarations(fragments.Builder);
        discovery.Discover(() => Assert.Same(point, discovery.Find(TypeName("Inherited"), nested.Scope)));
        Assert.Null(child.BaseType);
    }

    [Fact]
    public void ATransparentAliasUsesItsConstructedNestedArgument()
    {
        var fragments = new BindingFragments();
        var outer = new ClassType("Outer<>", "Probe", fragments.Types, null, Body("Outer"));
        AddParameter(outer, "T");
        fragments.Register(outer);
        var inner = new ClassType("Inner<>", "Probe", outer.Scope, outer, Body("Inner"));
        AddParameter(inner, "U");
        outer.NestedTypes.Add(inner);
        var identity = RegisterIdentity(fragments);
        var source = ThroughIdentity(new NestedGenericSingleTypeRefSingleTypeRefNode
        {
            Outer = Name("Outer"),
            OuterArgs = TypeArguments("Int32"),
            Nested = Name("Inner"),
            TypeArgs = TypeArguments("String"),
        });

        var discovery = new NewtypeSourceDeclarations(fragments.Builder);

        discovery.Discover(() => Assert.Same(inner, discovery.Find(source, fragments.Types)));
        Assert.Null(identity.AliasedType);
    }

    [Fact]
    public void ATransparentAliasUsesItsTupleArgument()
    {
        var fragments = new BindingFragments();
        _ = RegisterIdentity(fragments);
        var source = ThroughIdentity(new TupleSingleTypeRefSingleTypeRefNode
        {
            First = new TupleTypeElementNode { Type = TypeName("Int32") },
            Rest = new TupleTypeElementNode { Type = TypeName("String") },
        });

        var discovery = new NewtypeSourceDeclarations(fragments.Builder);

        discovery.Discover(() =>
        {
            var tuple = Assert.IsType<TupleType>(discovery.Find(source, fragments.Types));
            Assert.Equal([fragments.Built.Type("Int32"), fragments.Built.Type("String")], tuple.ElementTypes);
        });
    }

    [Fact]
    public void AnInheritedAliasClosesItsTargetThroughTheConstructedBase()
    {
        var fragments = new BindingFragments();
        var parent = new ClassType("Base<>", "Probe", fragments.Types, null, Body("Base"));
        AddParameter(parent, "T");
        fragments.Register(parent);
        var point = new StructType("Point", "Probe", parent.Scope, parent, Body("Point"));
        parent.NestedTypes.Add(point);
        var inherited = Alias("Inherited", "Point", parent.Scope, parent);
        inherited.AliasedType = point;
        parent.NestedTypes.Add(inherited);
        var child = new ClassType("Derived", "Probe", fragments.Types, null, Body("Derived"))
        {
            BaseType = new ConstructedType(parent, [fragments.Built.Type("Int32")]),
        };

        var actual = fragments.Builder.Resolver.Resolve(TypeName("Inherited"), child.Scope);

        var closed = Assert.IsType<ConstructedType>(actual);
        Assert.Same(point, closed.Definition);
        var enclosing = Assert.IsType<ConstructedType>(closed.Enclosing);
        Assert.Same(parent, enclosing.Definition);
        Assert.Same(fragments.Built.Type("Int32"), Assert.Single(enclosing.TypeArguments));
    }

    [Fact]
    public void ACloneResolvesASiblingBaseUnderTheSourcesEnclosingConstruction()
    {
        var fragments = new BindingFragments();
        var outer = new ClassType("Outer<>", "Probe", fragments.Types, null, Body("Outer"));
        AddParameter(outer, "T");
        var parent = new ClassType("Parent", "Probe", outer.Scope, outer, Body("Parent"));
        var child = new ClassType("Inner<>", "Probe", outer.Scope, outer, Body("Inner", "Parent"));
        outer.NestedTypes.AddRange([parent, child]);
        var integer = fragments.Built.Type("Int32");
        var lexical = new CloneScope(outer.Scope, child, fragments.Types)
        {
            Enclosing = new ConstructedType(outer, [integer]),
        };
        var clone = new ClassType("Wrapped", "Probe", lexical, null, child.DeclarationNode);

        fragments.Builder.Bases.Resolve(child.DeclarationNode!, clone);

        var closed = Assert.IsType<ConstructedType>(clone.BaseType);
        Assert.Same(parent, closed.Definition);
        Assert.Same(outer, closed.Enclosing!.Definition);
        Assert.Same(integer, Assert.Single(closed.Enclosing.TypeArguments));
    }

    [Fact]
    public void ACloneCarriesTheSourcesOwnArgumentsIntoReferencesToItsNestedType()
    {
        var fragments = new BindingFragments();
        var outer = new ClassType("Outer<>", "Probe", fragments.Types, null, Body("Outer"));
        AddParameter(outer, "T");
        var child = new ClassType("Inner<>", "Probe", outer.Scope, outer, Body("Inner"));
        AddParameter(child, "U");
        outer.NestedTypes.Add(child);
        var leaf = new ClassType("Leaf", "Probe", child.Scope, child, Body("Leaf"));
        child.NestedTypes.Add(leaf);
        var integer = fragments.Built.Type("Int32");
        var text = fragments.Built.Type("String");
        var lexical = new CloneScope(outer.Scope, child, fragments.Types)
        {
            Enclosing = new ConstructedType(outer, [integer]),
            Arguments = [text],
        };

        var resolved = Assert.IsType<ConstructedType>(fragments.Builder.Resolver.Resolve(TypeName("Leaf"), lexical));
        Assert.Same(leaf, resolved.Definition);
        var enclosing = Assert.IsType<ConstructedType>(resolved.Enclosing);
        Assert.Same(child, enclosing.Definition);
        Assert.Same(text, Assert.Single(enclosing.TypeArguments));
        Assert.Same(integer, Assert.Single(enclosing.Enclosing!.TypeArguments));
    }

    private static TypeAlias RegisterIdentity(BindingFragments fragments)
    {
        var identity = Alias("Identity<>", "T", fragments.Types, null);
        identity.TypeParametersList.Add(new TypeParameter("T", 0, identity.Scope, identity));
        fragments.Register(identity);
        return identity;
    }

    private static TypeReferenceNode ThroughIdentity(SingleTypeRefNode argument)
    {
        return new TypeReferenceNode
        {
            First = new NamedSingleTypeRefSingleTypeRefNode
            {
                Name = Name("Identity"),
                TypeArgs = new TypeArgumentListNode
                {
                    TypeArgument = new TypeReferenceTypeArgumentTypeArgumentNode { Type = new TypeReferenceNode { First = argument } },
                },
            },
        };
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