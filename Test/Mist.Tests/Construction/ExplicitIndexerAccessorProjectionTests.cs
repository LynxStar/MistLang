using Mist.Generated;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Construction;

[Trait("Tier", "2")]
public sealed class ExplicitIndexerAccessorProjectionTests
{
    private readonly BindingFragments f = new();

    [Fact]
    public void BlockAccessorsRetainTheirOwnSyntaxBlocks()
    {
        var declaration = ParsedSyntax.Parse("""
            Int32 this[Int32 slot] {
                get { return stored; }
                set { stored = value; }
            }
            """, MistParser.WithPositions.ParseIndexerDeclaration);
        var accessors = Assert.IsType<BlockIndexerBodyIndexerBodyNode>(declaration.Body).Accessors;
        var getterBody = Assert.IsType<BlockGetAccessorAccessorDeclarationNode>(accessors[0]).Body;
        var setterBody = Assert.IsType<BlockSetAccessorAccessorDeclarationNode>(accessors[1]).Body;

        var indexer = Build(declaration);

        var getter = Assert.IsType<PropertyAccessor>(indexer.Getter);
        var setter = Assert.IsType<PropertyAccessor>(indexer.Setter);
        Assert.False(getter.IsAuto);
        Assert.False(setter.IsAuto);
        Assert.False(setter.IsInit);
        Assert.Same(getterBody, getter.Body?.Node);
        Assert.Same(setterBody, setter.Body?.Node);
        Assert.Null(getter.ExpressionBody);
        Assert.Null(setter.ExpressionBody);
    }

    [Fact]
    public void ExpressionAccessorsRetainTheirOwnSyntaxExpressions()
    {
        var declaration = ParsedSyntax.Parse("""
            Int32 this[Int32 slot] {
                set => stored = value;
                get => stored;
            }
            """, MistParser.WithPositions.ParseIndexerDeclaration);
        var accessors = Assert.IsType<BlockIndexerBodyIndexerBodyNode>(declaration.Body).Accessors;
        var setterExpression = Assert.IsType<ExpressionSetAccessorAccessorDeclarationNode>(accessors[0]).Expression;
        var getterExpression = Assert.IsType<ExpressionGetAccessorAccessorDeclarationNode>(accessors[1]).Expression;

        var indexer = Build(declaration);

        var getter = Assert.IsType<PropertyAccessor>(indexer.Getter);
        var setter = Assert.IsType<PropertyAccessor>(indexer.Setter);
        Assert.False(getter.IsAuto);
        Assert.False(setter.IsAuto);
        Assert.False(setter.IsInit);
        Assert.Same(getterExpression, Assert.IsType<UnresolvedExpression>(getter.ExpressionBody).Node);
        Assert.Same(setterExpression, Assert.IsType<UnresolvedExpression>(setter.ExpressionBody).Node);
        Assert.Null(getter.Body);
        Assert.Null(setter.Body);
    }

    private Indexer Build(IndexerDeclarationNode declaration)
    {
        var host = new ClassType("Holder", "Probe", f.Types, null, null);
        host.FieldsList.Add(new Field("stored", f.Built.Type("Int32"), OwnershipKind.Unrestricted, new MemberModifiers())
        {
            DeclaringType = host,
        });
        var resolver = f.Builder.Resolver;
        new IndexerBuilder(f.Builder, resolver, new AccessorBuilder(f.Builder),
            new ParameterBuilder(resolver, f.Builder.Attributes, f.Diagnostics), new ConstraintResolver(f.Builder, resolver)).Resolve(declaration, host);

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        var indexer = Assert.Single(host.IndexersList);
        Assert.Same(host, indexer.DeclaringType);
        Assert.Same(declaration, indexer.DeclarationNode);
        return indexer;
    }
}