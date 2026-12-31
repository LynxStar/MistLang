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
        var declaration = ParsedSyntax.Parse("enum Access : Byte { Read }", MistParser.WithPositions.ParseEnumDeclaration);
        // A packed specifier with no word has no Mist spelling.
        declaration.Packed = At<PackedSpecifierNode>();
        var source = new EnumType("Access", "Probe", fragments.Types, null, declaration) { Assembly = assembly };
        var copyDeclaration = ParsedSyntax.Parse("type Rights = new Access;", MistParser.WithPositions.ParseNewtypeDeclaration);
        var copy = new Newtype(generic ? "Rights<>" : "Rights", "Probe", fragments.Types, null, copyDeclaration) { Assembly = assembly };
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

        var alias = Alias("Alias<>", "type Alias = Outer<T>;", fragments.Types, null);
        alias.TypeParametersList.Add(new TypeParameter("T", 0, alias.Scope, alias));
        fragments.Register(alias);

        var source = TypeReference("Alias<Int32>.Middle.Inner<String>");

        var discovery = NewtypeSourceDeclarations.ForDiscovery(fragments.Builder);
        Assert.Same(inner, discovery.Find(source, fragments.Types));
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
        var alias = Alias("OuterInt", "type OuterInt = Outer<Int32>;", fragments.Types, null);
        fragments.Register(alias);
        var source = TypeReference("OuterInt.Inner<String>.Leaf");
        var discovery = NewtypeSourceDeclarations.ForDiscovery(fragments.Builder);

        Assert.Same(leaf, discovery.Find(source, fragments.Types));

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
        parent.NestedTypes.Add(Alias("Inherited", "type Inherited = Point;", parent.Scope, parent));

        var child = new ClassType("Derived", "Probe", fragments.Types, null, Body("Derived", "Base"));
        var nested = new ClassType("Nested", "Probe", child.Scope, child, Body("Nested"));
        var discovery = NewtypeSourceDeclarations.ForDiscovery(fragments.Builder);
        Assert.Same(point, discovery.Find(TypeReference("Inherited"), nested.Scope));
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
        var originalBody = Body("Original", generic ? "Grand<Int32>" : "Grand");
        if(generic)
        {
            AddParameter(grand, "T");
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
        var qualifier = qualified ? "BaseCopy." : "";
        var path = intermediateGeneric ? "Path<String>." : "";
        var declaration = ParsedSyntax.Parse($"type Spot = new {qualifier}{path}Point;", MistParser.WithPositions.ParseNewtypeDeclaration);
        var spot = new Newtype("Spot", "Probe", derived.Scope, derived, declaration)
        {
            Assembly = assembly,
        };
        derived.NestedTypes.Add(spot);
        var baseCopy = new Newtype("BaseCopy", "Probe", fragments.Types, null, ParsedSyntax.Parse("type BaseCopy = new Original;", MistParser.WithPositions.ParseNewtypeDeclaration))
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
        var source = TypeReference("Identity<Outer<Int32>.Inner<String>>");

        var discovery = NewtypeSourceDeclarations.ForDiscovery(fragments.Builder);

        Assert.Same(inner, discovery.Find(source, fragments.Types));
        Assert.Null(identity.AliasedType);
    }

    [Fact]
    public void ATransparentAliasUsesItsTupleArgument()
    {
        var fragments = new BindingFragments();
        _ = RegisterIdentity(fragments);
        var source = TypeReference("Identity<(Int32, String)>");

        var discovery = NewtypeSourceDeclarations.ForDiscovery(fragments.Builder);

        var tuple = Assert.IsType<TupleType>(discovery.Find(source, fragments.Types));
        Assert.Equal([fragments.Built.Type("Int32"), fragments.Built.Type("String")], tuple.ElementTypes);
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
        var inherited = Alias("Inherited", "type Inherited = Point;", parent.Scope, parent);
        inherited.AliasedType = point;
        parent.NestedTypes.Add(inherited);
        var child = new ClassType("Derived", "Probe", fragments.Types, null, Body("Derived"))
        {
            BaseType = new ConstructedType(parent, [fragments.Built.Type("Int32")]),
        };

        var actual = fragments.Builder.Resolver.Resolve(TypeReference("Inherited"), child.Scope);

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

        var resolved = Assert.IsType<ConstructedType>(fragments.Builder.Resolver.Resolve(TypeReference("Leaf"), lexical));
        Assert.Same(leaf, resolved.Definition);
        var enclosing = Assert.IsType<ConstructedType>(resolved.Enclosing);
        Assert.Same(child, enclosing.Definition);
        Assert.Same(text, Assert.Single(enclosing.TypeArguments));
        Assert.Same(integer, Assert.Single(enclosing.Enclosing!.TypeArguments));
    }

    private static TypeAlias RegisterIdentity(BindingFragments fragments)
    {
        var identity = Alias("Identity<>", "type Identity = T;", fragments.Types, null);
        identity.TypeParametersList.Add(new TypeParameter("T", 0, identity.Scope, identity));
        fragments.Register(identity);
        return identity;
    }

    private static TypeReferenceNode TypeReference(string text)
    {
        return ParsedSyntax.Parse(text, MistParser.WithPositions.ParseTypeReference);
    }

    private static BodyTypeTypeDeclarationNode Body(string name, string? baseName = null)
    {
        var baseClause = baseName is null ? "" : $" : {baseName}";
        return Assert.IsType<BodyTypeTypeDeclarationNode>(
            ParsedSyntax.Parse($"class {name}{baseClause} {{ }}", MistParser.WithPositions.ParseTypeDeclaration));
    }

    private static TypeAlias Alias(string name, string text, Scope scope, MistType? declaringType)
    {
        var declaration = ParsedSyntax.Parse(text, MistParser.WithPositions.ParseTypeAliasDeclaration);
        return new TypeAlias(name, "Probe", scope, declaringType, declaration);
    }

    private static void AddParameter(MemberType owner, string name)
    {
        owner.TypeParametersList.Add(new TypeParameter(name, owner.TypeParametersList.Count, owner.Scope, owner));
    }
}