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
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void APackedEnumNewtypeKeepsNominalMembersAndItsLayoutContract(bool generic)
    {
        var fragments = new BindingFragments();
        var assembly = fragments.Built.Model.AddSelfAssembly("Probe", isLibrary: true);
        var declaration = At<EnumDeclarationNode>();
        declaration.Name = Token("Access");
        declaration.Packed = At<PackedSpecifierNode>();
        declaration.Type = TypeName("Byte");
        declaration.Members = new EnumMemberListNode { EnumMember = new EnumMemberNode { Name = Token("Read") } };
        var source = new EnumType("Access", "Probe", fragments.Types, null, declaration) { Assembly = assembly };
        var copy = new Newtype(generic ? "Rights<>" : "Rights", "Probe", fragments.Types, null, new NewtypeDeclarationNode { SourceType = TypeName("Access") }) { Assembly = assembly };
        if(generic)
        {
            copy.TypeParametersList.Add(new TypeParameter("T", 0, copy.Scope, copy));
        }

        fragments.Register(source);
        fragments.Register(copy);

        NewtypeCloner.CloneAll(fragments.Builder);
        var clone = Assert.IsType<EnumType>(fragments.Built.Model.FindQualifiedType(generic ? "Probe.Rights<>" : "Probe.Rights"));
        var builder = new EnumTypeBuilder(fragments.Builder, fragments.Builder.Resolver);
        builder.Build(clone);
        builder.Build(source);

        Assert.Equal(generic ? 1 : 0, clone.TypeParametersList.Count);
        Assert.Same(source, clone.PackedSource);
        Assert.Same(source, clone.PackedSourceType);
        Assert.Same(source.Packing, clone.Packing);
        Assert.True(clone.IsFlags);
        Assert.True(clone.HasFlagBacking);
        Assert.Same(source.UnderlyingType, clone.UnderlyingType);
        Assert.Equal("Read", Assert.Single(clone.MembersList).Name);
        Assert.NotSame(source.MembersList[0], clone.MembersList[0]);
        _ = Assert.Single(source.MembersList);
    }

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

        var alias = Alias("Alias<>", "Outer", fragments.Types, null, TypeArguments("T"));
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
    public void AClosedAliasBeforeAGenericQualifierPreservesBothEnclosingArguments()
    {
        var fragments = new BindingFragments();
        var outer = new ClassType("Outer<>", "Probe", fragments.Types, null, Body("Outer"));
        AddParameter(outer, "T");
        fragments.Register(outer);
        var inner = new ClassType("Inner<>", "Probe", outer.Scope, outer, Body("Inner"));
        AddParameter(inner, "U");
        outer.NestedTypes.Add(inner);
        var leaf = new StructType("Leaf", "Probe", inner.Scope, inner, Body("Leaf"));
        inner.NestedTypes.Add(leaf);
        var alias = Alias("OuterInt", "Outer", fragments.Types, null, TypeArguments("Int32"));
        fragments.Register(alias);
        var source = new TypeReferenceNode
        {
            First = new NestedGenericSingleTypeRefSingleTypeRefNode
            {
                Outer = new QualifiedIdentifierNode { IDENTIFIER = Token("OuterInt"), IDENTIFIERs = [Token("Inner")] },
                OuterArgs = TypeArguments("String"),
                Nested = Name("Leaf"),
            },
        };
        var discovery = new NewtypeSourceDeclarations(fragments.Builder);

        discovery.Discover(() => Assert.Same(leaf, discovery.Find(source, fragments.Types)));

        var resolver = fragments.Builder.Resolver;
        alias.AliasedType = resolver.Resolve(alias.DeclarationNode.Type.First.Type, alias.Scope);
        var bound = Assert.IsType<ConstructedType>(resolver.Resolve(source, fragments.Types));
        Assert.Same(leaf, bound.Definition);
        var enclosing = Assert.IsType<ConstructedType>(bound.Enclosing);
        Assert.Same(inner, enclosing.Definition);
        Assert.Same(fragments.Built.Type("String"), Assert.Single(enclosing.TypeArguments));
        Assert.Same(outer, enclosing.Enclosing!.Definition);
        Assert.Same(fragments.Built.Type("Int32"), Assert.Single(enclosing.Enclosing.TypeArguments));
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

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, true, false)]
    [InlineData(false, true, true)]
    [InlineData(true, true, true)]
    public void ANewtypeSourceResolvesThroughAForwardDeclaredClonedBase(bool qualified, bool generic, bool intermediateGeneric)
    {
        var fragments = new BindingFragments();
        var model = fragments.Built.Model;
        var assembly = model.AddSelfAssembly("Probe");
        var grand = new ClassType(generic ? "Grand<>" : "Grand", "Probe", fragments.Types, null, Body("Grand"));
        var originalBody = Body("Original", "Grand");
        if(generic)
        {
            AddParameter(grand, "T");
            originalBody.TypeBody.BaseList!.First.TypeArgs = TypeArguments("Int32");
        }

        var pointOwner = grand;
        if(intermediateGeneric)
        {
            pointOwner = new ClassType("Path<>", "Probe", grand.Scope, grand, Body("Path"));
            AddParameter(pointOwner, "U");
            grand.NestedTypes.Add(pointOwner);
        }

        var point = new StructType("Point", "Probe", pointOwner.Scope, pointOwner, Body("Point"));
        pointOwner.NestedTypes.Add(point);
        var original = new ClassType("Original", "Probe", fragments.Types, null, originalBody);
        var derived = new ClassType("Derived", "Probe", fragments.Types, null, Body("Derived", "BaseCopy"));
        var source = TypeName("Point");
        if(intermediateGeneric)
        {
            source.First = new NestedGenericSingleTypeRefSingleTypeRefNode
            {
                Outer = qualified
                    ? new QualifiedIdentifierNode { IDENTIFIER = Token("BaseCopy"), IDENTIFIERs = [Token("Path")] }
                    : Name("Path"),
                OuterArgs = TypeArguments("String"),
                Nested = Name("Point"),
            };
        }
        else if(qualified)
        {
            ((NamedSingleTypeRefSingleTypeRefNode)source.First).Name =
                new QualifiedIdentifierNode { IDENTIFIER = Token("BaseCopy"), IDENTIFIERs = [Token("Point")] };
        }

        var spot = new Newtype("Spot", "Probe", derived.Scope, derived, new NewtypeDeclarationNode { SourceType = source })
        {
            Assembly = assembly,
        };
        derived.NestedTypes.Add(spot);
        var baseCopy = new Newtype("BaseCopy", "Probe", fragments.Types, null, new NewtypeDeclarationNode { SourceType = TypeName("Original") })
        {
            Assembly = assembly,
        };
        fragments.Register(grand);
        fragments.Register(original);
        fragments.Register(derived);
        Assert.True(model.RegisterType(spot));
        fragments.Register(baseCopy);

        NewtypeCloner.CloneAll(fragments.Builder);
        var spotClone = Assert.IsType<StructType>(model.FindQualifiedType("Probe.Derived.Spot"));
        var baseClone = Assert.IsType<ClassType>(model.FindQualifiedType("Probe.BaseCopy"));
        Assert.Same(point, spotClone.CloneSource);

        fragments.Builder.Resolver.ResolveBase = new NewtypeSourceDeclarations(fragments.Builder).ResolveBase;
        NewtypeCloner.BindSources([spotClone, baseClone], fragments.Builder);

        Assert.Same(baseClone, derived.BaseType);
        if(generic)
        {
            var bound = Assert.IsType<ConstructedType>(spotClone.CloneSourceType);
            Assert.Same(point, bound.Definition);
            var enclosing = Assert.IsType<ConstructedType>(bound.Enclosing);
            if(intermediateGeneric)
            {
                Assert.Same(pointOwner, enclosing.Definition);
                Assert.Same(fragments.Built.Type("String"), Assert.Single(enclosing.TypeArguments));
                enclosing = Assert.IsType<ConstructedType>(enclosing.Enclosing);
            }

            Assert.Same(grand, enclosing.Definition);
            Assert.Same(fragments.Built.Type("Int32"), Assert.Single(enclosing.TypeArguments));
        }
        else
        {
            Assert.Same(point, spotClone.CloneSourceType);
        }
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
        return new TypeAlias(name, "Probe", scope, declaringType, declaration);
    }

    private static void AddParameter(MemberType owner, string name)
    {
        owner.TypeParametersList.Add(new TypeParameter(name, owner.TypeParametersList.Count, owner.Scope, owner));
    }
}