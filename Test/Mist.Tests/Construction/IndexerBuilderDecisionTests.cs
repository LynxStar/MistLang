using Mist.Generated;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Construction.Resolution;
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
        var declaration = Declaration(("row", "Int32"), ("column", "Int64"));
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

        var first = Build(Declaration(("slot", "Int32")), host);
        var second = Build(Declaration(("key", "String"), ("fallback", "Int32")), host);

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
        var attribute = BindingFragments.At<AttributeNode>(20);
        attribute.Name = BindingFragments.Name("Mark");
        var host = Class();
        var declaration = Declaration(("slot", "Int32"));
        declaration.Attributes = [new AttributeListNode { Attribute = attribute }];

        var indexer = Build(declaration, host);

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.Same(mark, Assert.Single(indexer.DeclaredAttributesList).AttributeType);
        Assert.Empty(host.DeclaredAttributesList);
        Assert.All(indexer.ParametersList, parameter => Assert.Empty(parameter.DeclaredAttributesList));
    }

    private Indexer Build(IndexerDeclarationNode declaration, ClassType host)
    {
        var resolver = f.Builder.Resolver;
        new IndexerBuilder(f.Builder, resolver, new AccessorBuilder(f.Builder),
            new ParameterBuilder(resolver, f.Builder.Attributes, f.Diagnostics), new ConstraintResolver(f.Builder, resolver)).Resolve(declaration, host);
        return host.IndexersList[^1];
    }

    private static IndexerDeclarationNode Declaration(params (string Name, string Type)[] parameters)
    {
        var written = parameters.Select(parameter => new ParameterNode
        {
            Type = BindingFragments.TypeName(parameter.Type),
            Name = BindingFragments.Token(parameter.Name),
        }).ToArray();
        var getter = BindingFragments.At<BlockGetAccessorAccessorDeclarationNode>(40);
        getter.Body = new BlockNode();
        var declaration = BindingFragments.At<IndexerDeclarationNode>();
        declaration.Type = BindingFragments.TypeName("Int32");
        declaration.Parameters = new ParameterListNode { Parameter = written[0], Parameters = [.. written.Skip(1)] };
        declaration.Body = new BlockIndexerBodyIndexerBodyNode { Accessors = [getter] };
        return declaration;
    }

    private ClassType Class()
    {
        return new ClassType("Holder", "Probe", f.Types, null, null);
    }
}