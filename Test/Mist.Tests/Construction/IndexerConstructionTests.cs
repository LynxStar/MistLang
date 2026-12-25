using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Construction;

[Trait("Tier", "2")]
public sealed class IndexerConstructionTests
{
    private readonly BindingFragments f = new();

    [Fact]
    public void AnAutoAccessorOnAConcreteTypesIndexerIsRefusedAtEachAccessor()
    {
        var indexer = Build(Class(), [], BindingFragments.At<AutoGetAccessorAccessorDeclarationNode>(40), BindingFragments.At<AutoSetAccessorAccessorDeclarationNode>(50));

        var diagnostics = f.Diagnostics.ToImmutableArray();
        Assert.Equal(["MIST0330", "MIST0330"], diagnostics.Select(diagnostic => diagnostic.Number.Value));
        Assert.Equal([41, 51], diagnostics.Select(diagnostic => diagnostic.Position().Start.Column));
        Assert.NotNull(indexer.Getter);
        Assert.NotNull(indexer.Setter);
    }

    [Theory]
    [InlineData("abstract")]
    [InlineData("intrinsic")]
    public void AutoAccessorsAreAdmittedOnAnAbstractOrIntrinsicIndexer(string kind)
    {
        MemberType host = kind == "abstract" ? new AbstractType("Shape", "Probe", f.Types, null, null) : Class(intrinsic: true);
        ModifierNode[] modifiers = kind == "abstract" ? [] : [new PublicModifierModifierNode(), new IntrinsicModifierModifierNode()];

        var indexer = Build(host, modifiers, BindingFragments.At<AutoGetAccessorAccessorDeclarationNode>(40), BindingFragments.At<AutoSetAccessorAccessorDeclarationNode>(50));

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.True(indexer.Getter!.IsAuto);
        Assert.True(indexer.Setter!.IsAuto);
    }

    [Theory]
    [InlineData("auto")]
    [InlineData("block")]
    [InlineData("expression")]
    public void AnInitAccessorOnAnIndexerIsRefusedAtTheIndexerAndBuildsNoSetter(string form)
    {
        var indexer = Build(Class(), [], BlockGet(40), Init(form, 50));

        var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Equal("MIST0312", diagnostic.Number.Value);
        Assert.Equal(31, diagnostic.Position().Start.Column);
        Assert.NotNull(indexer.Getter);
        Assert.Null(indexer.Setter);
    }

    [Fact]
    public void AnIndexerWhoseOnlyAccessorIsInitAlsoHasAnEmptyAccessorList()
    {
        var indexer = Build(Class(), [], Init("block", 50));

        var diagnostics = f.Diagnostics.ToImmutableArray();
        Assert.Equal(["MIST0312", "MIST0311"], diagnostics.Select(diagnostic => diagnostic.Number.Value));
        Assert.All(diagnostics, diagnostic => Assert.Equal(31, diagnostic.Position().Start.Column));
        Assert.Null(indexer.Getter);
        Assert.Null(indexer.Setter);
    }

    [Theory]
    [InlineData("block-get")]
    [InlineData("expression-get")]
    [InlineData("block-set")]
    [InlineData("expression-set")]
    public void ABodyOnAnIntrinsicIndexersAccessorIsRefusedAtTheAccessor(string accessor)
    {
        AccessorDeclarationNode written = accessor switch
        {
            "block-get" => BlockGet(40),
            "expression-get" => WithExpression(BindingFragments.At<ExpressionGetAccessorAccessorDeclarationNode>(40)),
            "block-set" => WithBody(BindingFragments.At<BlockSetAccessorAccessorDeclarationNode>(40)),
            _ => WithExpression(BindingFragments.At<ExpressionSetAccessorAccessorDeclarationNode>(40)),
        };

        _ = Build(Class(intrinsic: true), [new PublicModifierModifierNode(), new IntrinsicModifierModifierNode()], written);

        var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Equal("MIST0326", diagnostic.Number.Value);
        Assert.Equal(41, diagnostic.Position().Start.Column);
    }

    [Fact]
    public void AnIntrinsicIndexerOutsideAnIntrinsicTypeIsRefused()
    {
        _ = Build(Class(), [new PublicModifierModifierNode(), new IntrinsicModifierModifierNode()], BindingFragments.At<AutoGetAccessorAccessorDeclarationNode>(40));

        var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Equal("MIST0328", diagnostic.Number.Value);
        Assert.Equal(31, diagnostic.Position().Start.Column);
    }

    [Fact]
    public void ANonPublicIntrinsicIndexerIsRefused()
    {
        _ = Build(Class(intrinsic: true), [new PrivateModifierModifierNode(), new IntrinsicModifierModifierNode()], BindingFragments.At<AutoGetAccessorAccessorDeclarationNode>(40));

        var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Equal("MIST0329", diagnostic.Number.Value);
        Assert.Equal(31, diagnostic.Position().Start.Column);
    }

    [Theory]
    [InlineData(OwnershipKind.Owned, true, true)]
    [InlineData(OwnershipKind.Owned, false, false)]
    [InlineData(OwnershipKind.Unrestricted, true, true)]
    [InlineData(OwnershipKind.Unrestricted, false, true)]
    [InlineData(OwnershipKind.Borrowed, false, false)]
    [InlineData(OwnershipKind.Frozen, false, false)]
    [InlineData(OwnershipKind.ReadonlyRef, false, false)]
    public void AProjectedGetterRequiresAnElementThatCanStayInPlace(OwnershipKind mode, bool undisciplined, bool present)
    {
        var host = new ClassType("Holder<>", "Probe", f.Types, null, null)
        {
            ProjectionMode = mode,
            IsUndisciplinedProjection = undisciplined,
        };
        var slot = new TypeParameter("T", 0, host.Scope, host) { ProjectedOwnership = mode };
        if(mode == OwnershipKind.Owned)
        {
            slot.ConstraintsList.Add(new KeywordConstraint(undisciplined ? TypeParameterConstraintKind.Owned : TypeParameterConstraintKind.Affine));
        }

        host.TypeParametersList.Add(slot);
        Resolve(host, "T", [], BlockGet(40));

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.Equal(present, host.IndexersList.Count != 0);
        if(present)
        {
            Assert.Same(mode == OwnershipKind.Owned ? slot : null, Assert.Single(host.IndexersList).ReadCondition);
        }
    }

    [Theory]
    [InlineData("int", true, true)]
    [InlineData("engine", true, false)]
    [InlineData("owned-parameter", true, false)]
    [InlineData("int", false, true)]
    [InlineData("engine", false, false)]
    [InlineData("owned-parameter", false, false)]
    public void AGetterOnOwnedStorageRequiresProofAtTheActualClosing(string argument, bool generated, bool available)
    {
        var types = new OwnedTypeArgumentShapes();
        var host = new ClassType("Holder<>", "Probe", f.Types, null, null)
        {
            IsUndisciplinedProjection = generated,
            ProjectionClones = types.Clones,
        };
        var slot = new TypeParameter("T", 0, host.Scope, host) { ProjectedOwnership = OwnershipKind.Owned };
        slot.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Owned));
        host.TypeParametersList.Add(slot);
        Resolve(host, "T", [], BlockGet(40));
        var closing = new ConstructedType(host, [types.Of(argument)]);

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.Equal(available, Indexability.Indexers(closing).Count != 0);
        Assert.Empty(Indexability.Indexers(host));
    }

    private Indexer Build(MemberType host, ModifierNode[] modifiers, params AccessorDeclarationNode[] accessors)
    {
        Resolve(host, "Int32", modifiers, accessors);
        return Assert.Single(host.IndexersList);
    }

    private void Resolve(MemberType host, string result, ModifierNode[] modifiers, params AccessorDeclarationNode[] accessors)
    {
        var declaration = BindingFragments.At<IndexerDeclarationNode>();
        declaration.Modifiers = [.. modifiers];
        declaration.Type = BindingFragments.TypeName(result);
        declaration.Parameters = new ParameterListNode { Parameter = new ParameterNode { Type = BindingFragments.TypeName("Int32"), Name = BindingFragments.Token("slot") }, Parameters = [] };
        declaration.Body = new BlockIndexerBodyIndexerBodyNode { Accessors = [.. accessors] };

        var resolver = f.Builder.Resolver;
        new IndexerBuilder(f.Builder, resolver, new AccessorBuilder(f.Builder),
            new ParameterBuilder(resolver, f.Builder.Attributes, f.Diagnostics), new ConstraintResolver(f.Builder, resolver)).Resolve(declaration, host);
    }

    private ClassType Class(bool intrinsic = false)
    {
        return new ClassType("Holder", "Probe", f.Types, null, null)
        {
            Modifiers = new MemberModifiers { IsIntrinsic = intrinsic },
        };
    }

    private static BlockGetAccessorAccessorDeclarationNode BlockGet(int offset)
    {
        return WithBody(BindingFragments.At<BlockGetAccessorAccessorDeclarationNode>(offset));
    }

    private static AccessorDeclarationNode Init(string form, int offset)
    {
        return form switch
        {
            "auto" => BindingFragments.At<AutoInitAccessorAccessorDeclarationNode>(offset),
            "block" => WithBody(BindingFragments.At<BlockInitAccessorAccessorDeclarationNode>(offset)),
            _ => WithExpression(BindingFragments.At<ExpressionInitAccessorAccessorDeclarationNode>(offset)),
        };
    }

    private static T WithBody<T>(T accessor) where T : AccessorDeclarationNode
    {
        switch(accessor)
        {
            case BlockGetAccessorAccessorDeclarationNode get:
                get.Body = new BlockNode();
                break;
            case BlockSetAccessorAccessorDeclarationNode set:
                set.Body = new BlockNode();
                break;
            case BlockInitAccessorAccessorDeclarationNode init:
                init.Body = new BlockNode();
                break;
        }

        return accessor;
    }

    private static T WithExpression<T>(T accessor) where T : AccessorDeclarationNode
    {
        var expression = BindingFragments.Expression(BindingFragments.Identifier("slot"));
        switch(accessor)
        {
            case ExpressionGetAccessorAccessorDeclarationNode get:
                get.Expression = expression;
                break;
            case ExpressionSetAccessorAccessorDeclarationNode set:
                set.Expression = expression;
                break;
            case ExpressionInitAccessorAccessorDeclarationNode init:
                init.Expression = expression;
                break;
        }

        return accessor;
    }
}