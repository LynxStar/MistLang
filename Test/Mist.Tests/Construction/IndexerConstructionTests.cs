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
        var indexer = Build(Class(), "Int32 this[Int32 slot] { get; set; }");

        var diagnostics = f.Diagnostics.ToImmutableArray();
        Assert.Equal(["MIST0330", "MIST0330"], diagnostics.Select(diagnostic => diagnostic.Number.Value));
        Assert.Equal([26, 31], diagnostics.Select(diagnostic => diagnostic.Position().Start.Column));
        Assert.NotNull(indexer.Getter);
        Assert.NotNull(indexer.Setter);
    }

    [Theory]
    [InlineData("abstract")]
    [InlineData("intrinsic")]
    public void AutoAccessorsAreAdmittedOnAnAbstractOrIntrinsicIndexer(string kind)
    {
        MemberType host = kind == "abstract" ? new AbstractType("Shape", "Probe", f.Types, null, null) : Class(intrinsic: true);
        var declaration = kind == "abstract"
            ? "Int32 this[Int32 slot] { get; set; }"
            : "public intrinsic Int32 this[Int32 slot] { get; set; }";

        var indexer = Build(host, declaration);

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
        var indexer = Build(Class(), $"Int32 this[Int32 slot] {{ get {{ }} {Init(form)} }}");

        var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Equal("MIST0312", diagnostic.Number.Value);
        Assert.Equal(1, diagnostic.Position().Start.Column);
        Assert.NotNull(indexer.Getter);
        Assert.Null(indexer.Setter);
    }

    [Fact]
    public void AnIndexerWhoseOnlyAccessorIsInitAlsoHasAnEmptyAccessorList()
    {
        var indexer = Build(Class(), "Int32 this[Int32 slot] { init { } }");

        var diagnostics = f.Diagnostics.ToImmutableArray();
        Assert.Equal(["MIST0312", "MIST0311"], diagnostics.Select(diagnostic => diagnostic.Number.Value));
        Assert.All(diagnostics, diagnostic => Assert.Equal(1, diagnostic.Position().Start.Column));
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
        var written = accessor switch
        {
            "block-get" => "get { }",
            "expression-get" => "get => slot;",
            "block-set" => "set { }",
            _ => "set => slot;",
        };

        _ = Build(Class(intrinsic: true), $"public intrinsic Int32 this[Int32 slot] {{ {written} }}");

        var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Equal("MIST0326", diagnostic.Number.Value);
        Assert.Equal(43, diagnostic.Position().Start.Column);
    }

    [Fact]
    public void AnIntrinsicIndexerOutsideAnIntrinsicTypeIsRefused()
    {
        _ = Build(Class(), "public intrinsic Int32 this[Int32 slot] { get; }");

        var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Equal("MIST0328", diagnostic.Number.Value);
        Assert.Equal(1, diagnostic.Position().Start.Column);
    }

    [Fact]
    public void ANonPublicIntrinsicIndexerIsRefused()
    {
        _ = Build(Class(intrinsic: true), "private intrinsic Int32 this[Int32 slot] { get; }");

        var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Equal("MIST0329", diagnostic.Number.Value);
        Assert.Equal(1, diagnostic.Position().Start.Column);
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
        Resolve(host, "T this[Int32 slot] { get { } }");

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
        Resolve(host, "T this[Int32 slot] { get { } }");
        var closing = new ConstructedType(host, [types.Of(argument)]);

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.Equal(available, Indexability.Indexers(closing).Count != 0);
        Assert.Empty(Indexability.Indexers(host));
    }

    private Indexer Build(MemberType host, string text)
    {
        Resolve(host, text);
        return Assert.Single(host.IndexersList);
    }

    private void Resolve(MemberType host, string text)
    {
        var declaration = ParsedSyntax.Parse(text, MistParser.WithPositions.ParseIndexerDeclaration);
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

    private static string Init(string form)
    {
        return form switch
        {
            "auto" => "init;",
            "block" => "init { }",
            _ => "init => slot;",
        };
    }
}