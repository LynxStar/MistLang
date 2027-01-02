using Mist.Generated;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Construction;

[Trait("Tier", "2")]
public sealed class IndexerBuilderDecisionTests
{
    private readonly BindingFragments f = new();

    [Fact]
    public void AWhereClauseOnAnIndexerRefinesTheIndexerParameterItNames()
    {
        var host = Class();
        var clause = BindingFragments.At<AdhocRefinementConstraintWhereClauseNode>(60);
        clause.Name = BindingFragments.Token("column");
        clause.Predicate = BindingFragments.At<AndPatternNode>(62);
        var declaration = ParsedSyntax.Parse("Int32 this[Int32 row, Int64 column] { get { } }", MistParser.WithPositions.ParseIndexerDeclaration);
        declaration.Constraints = [clause];

        var indexer = Build(declaration, host);

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.Equal(["row", "column"], indexer.ParametersList.Select(parameter => parameter.Name));
        Assert.Same(f.Built.Type("Int32"), indexer.ParametersList[0].Type);
        var refined = Assert.IsType<RefinedType>(indexer.ParametersList[1].Type);
        Assert.Same(f.Built.Type("Int64"), refined.BaseType);
        Assert.Same(clause.Predicate, refined.PredicateNode);
    }

    [Fact]
    public void EachIndexerOwnsAMemberScopeBeneathItsTypeHoldingItsParameters()
    {
        var host = Class();

        var first = Build(ParsedSyntax.Parse("Int32 this[Int32 slot] { get { } }", MistParser.WithPositions.ParseIndexerDeclaration), host);
        var second = Build(ParsedSyntax.Parse("Int32 this[String key, Int32 fallback] { get { } }", MistParser.WithPositions.ParseIndexerDeclaration), host);

        Assert.Equal([first, second], host.IndexersList);
        var firstScope = Assert.IsType<MemberScope>(first.Scope);
        var secondScope = Assert.IsType<MemberScope>(second.Scope);
        Assert.NotSame(firstScope, secondScope);
        Assert.Same(host.Scope, firstScope.Parent);
        Assert.Same(host.Scope, secondScope.Parent);
        Assert.Equal(first.ParametersList, firstScope.Parameters);
        Assert.Equal(second.ParametersList, secondScope.Parameters);
    }

    [Fact]
    public void AnAttributeWrittenOnAnIndexerIsDeclaredOnThatIndexer()
    {
        var attributeBase = new ClassType("Attribute", "System", new Scope(null), null, null);
        var mark = new ClassType("MarkAttribute", "Probe", new Scope(null), null, null) { BaseType = attributeBase };
        f.Types.DeclareTopLevelType(mark.Name, mark);
        var host = Class();
        var declaration = ParsedSyntax.Parse("[Mark] Int32 this[Int32 slot] { get { } }", MistParser.WithPositions.ParseIndexerDeclaration);

        var indexer = Build(declaration, host);

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.Same(mark, Assert.Single(indexer.DeclaredAttributesList).AttributeType);
        Assert.Empty(host.DeclaredAttributesList);
        Assert.All(indexer.ParametersList, parameter => Assert.Empty(parameter.DeclaredAttributesList));
    }

    [Theory]
    [InlineData("set; init;", false)]
    [InlineData("set; init; set { }", true)]
    public void InitClearsOnlyTheSetterBuiltSoFar(string accessors, bool restored)
    {
        var declaration = ParsedSyntax.Parse($"async Int32 this[Int32 i] {{ {accessors} }}", MistParser.WithPositions.ParseIndexerDeclaration);

        var indexer = Build(declaration, Class());

        string[] expected = restored ? ["MIST0323", "MIST0330", "MIST0312"] : ["MIST0323", "MIST0330", "MIST0312", "MIST0311"];
        Assert.Equal(expected, f.Diagnostics.ToImmutableArray().Select(d => d.Number.Value));
        Assert.Equal(restored, indexer.Setter?.Body is not null);
        Assert.Null(indexer.Getter);
    }

    [Fact]
    public void OptionalStorageRetainsTheConditionalSlot()
    {
        var host = Class();
        var slot = new TypeParameter("T", 0, host.Scope, host) { ProjectedOwnership = OwnershipKind.Owned };
        slot.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Owned));
        host.TypeParametersList.Add(slot);
        var declaration = ParsedSyntax.Parse("T? this[Int32 i] { get { } }", MistParser.WithPositions.ParseIndexerDeclaration);

        var indexer = Build(declaration, host);

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.Same(slot, indexer.ReadCondition);
    }

    [Fact]
    public void FailedResultAndMissingAccessorsStillPublishTheDeclaration()
    {
        var declaration = ParsedSyntax.Parse("Missing this[Int32 i] { get; }", MistParser.WithPositions.ParseIndexerDeclaration);
        Assert.IsType<BlockIndexerBodyIndexerBodyNode>(declaration.Body).Accessors = default;

        var indexer = Build(declaration, Class());

        Assert.True(indexer.TypeIsFailed);
        Assert.Same(declaration, indexer.DeclarationNode);
        Assert.Equal("MIST0311", f.Diagnostics.ToImmutableArray().Last().Number.Value);
    }

    private Indexer Build(IndexerDeclarationNode declaration, ClassType host)
    {
        var resolver = f.Builder.Resolver;
        new IndexerBuilder(f.Builder, resolver, new AccessorBuilder(f.Builder),
            new ParameterBuilder(resolver, f.Builder.Attributes, f.Diagnostics), new ConstraintResolver(f.Builder, resolver)).Resolve(declaration, host);
        return host.IndexersList[^1];
    }

    private ClassType Class()
    {
        return new ClassType("Holder", "Probe", f.Types, null, null);
    }
}