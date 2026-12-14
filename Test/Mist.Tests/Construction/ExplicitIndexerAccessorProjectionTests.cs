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
        var getterBody = new BlockNode
        {
            Statements = [new ReturnStatementStatementNode { ReturnStatement = new ReturnStatementNode { Value = ReadStored() } }],
        };
        var setterBody = new BlockNode
        {
            Statements = [new ExpressionStatementStatementNode { ExpressionStatement = new ExpressionStatementNode { Expression = WriteStored() } }],
        };

        var indexer = Build(
            new BlockGetAccessorAccessorDeclarationNode { Body = getterBody },
            new BlockSetAccessorAccessorDeclarationNode { Body = setterBody });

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
        var getterExpression = ReadStored();
        var setterExpression = WriteStored();

        var indexer = Build(
            new ExpressionSetAccessorAccessorDeclarationNode { Expression = setterExpression },
            new ExpressionGetAccessorAccessorDeclarationNode { Expression = getterExpression });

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

    private Indexer Build(params AccessorDeclarationNode[] accessors)
    {
        var host = new ClassType("Holder", "Probe", f.Types, null, null);
        host.FieldsList.Add(new Field("stored", f.Built.Type("Int32"), OwnershipKind.Unrestricted, new MemberModifiers())
        {
            DeclaringType = host,
        });
        var declaration = new IndexerDeclarationNode
        {
            Type = BindingFragments.TypeName("Int32"),
            Parameters = new ParameterListNode
            {
                Parameter = new ParameterNode { Type = BindingFragments.TypeName("Int32"), Name = BindingFragments.Token("slot") },
                Parameters = [],
            },
            Body = new BlockIndexerBodyIndexerBodyNode { Accessors = [.. accessors] },
        };
        var resolver = f.Builder.Resolver;
        new IndexerBuilder(f.Builder, resolver, new AccessorBuilder(f.Builder),
            new ParameterBuilder(resolver, f.Builder.Attributes, f.Diagnostics), new ConstraintResolver(f.Builder, resolver)).Resolve(declaration, host);

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        var indexer = Assert.Single(host.IndexersList);
        Assert.Same(host, indexer.DeclaringType);
        Assert.Same(declaration, indexer.DeclarationNode);
        return indexer;
    }

    private static ExpressionNode ReadStored()
    {
        return BindingFragments.Expression(BindingFragments.Identifier("stored"));
    }

    private static ExpressionNode WriteStored()
    {
        var assignment = (AssignmentFormExpressionNode)ReadStored();
        assignment.Assignment.Group0 = new AssignmentNodeGroup0
        {
            Operator = BindingFragments.Token("="),
            Value = BindingFragments.Expression(BindingFragments.Identifier("value")),
        };
        return assignment;
    }
}