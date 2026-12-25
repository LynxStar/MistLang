using Mist.Generated;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class LambdaBinderDecisionTests
{
    [Fact]
    public void AStatedBlockLambdaKeepsItsOwnDelegateTypeAsTheCarrierInAMultipleCallableUnion()
    {
        var f = new BindingFragments();
        var text = f.Built.Type("String");
        var target = new UnionType([
            new FunctionType([text], text),
            new FunctionType([f.Built.Type("Int32")], f.Built.Type("Int32")),
        ]);
        f.Binding.TargetType = target;
        var syntax = BindingFragments.At<BlockLambdaLambdaExpressionNode>();
        syntax.Params = BindingFragments.Lambda(Read("x"), "String").Params;
        syntax.Body = new BlockNode { Statements = [Return(Read("x"))] };

        var lambda = Assert.IsType<LambdaExpression>(LambdaBinder.Bind(syntax, f.Binding, f.Builder));

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.Same(f.Built.Interner.GetOrCreateFunctionType([text], text), lambda.Type);
        Assert.Same(lambda.Type, lambda.UnionCarrierDelegateType);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnAsyncLambdaInATaskSlotBindsItsBodyAgainstTheTasksResult(bool block)
    {
        var f = new BindingFragments();
        var task = f.Built.Type("Task<>");
        task.TypeParametersList.Add(new TypeParameter("TResult", 0, task.Scope, task));
        f.Register(task);
        var narrow = HandBuiltModel.Class("Narrow");
        var wide = HandBuiltModel.Class("Wide");
        var conversion = HandBuiltModel.Conversion(narrow, narrow, wide);
        _ = f.Local("small", narrow);
        var target = f.Built.Interner.GetOrCreateFunctionType([], f.Built.Interner.GetOrCreateConstructedType(task, [wide]));
        f.Binding.TargetType = target;
        var parameters = new ParenthesizedLambdaParamsLambdaParameterListNode();
        LambdaModifierNode[] modifiers = [new AsyncLambdaModifierLambdaModifierNode()];
        LambdaExpressionNode syntax = block
            ? new BlockLambdaLambdaExpressionNode
            {
                Params = parameters,
                Modifiers = [.. modifiers],
                Body = new BlockNode { Statements = [Return(Read("small"))] },
            }
            : new ExpressionLambdaLambdaExpressionNode { Params = parameters, Modifiers = [.. modifiers], Body = Read("small") };
        var location = HandBuiltModel.Node(30);
        syntax.Span = location.Span;
        syntax.Origin = location.Origin;

        var lambda = Assert.IsType<LambdaExpression>(LambdaBinder.Bind(syntax, f.Binding, f.Builder));

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.Same(target, lambda.Type);
        var value = lambda.Result;
        if(block)
        {
            var returned = Assert.Single(LambdaBinder.Returns(lambda.Body!));
            Assert.Same(wide, returned.TargetType);
            value = returned.Value;
        }

        var converted = Assert.IsType<ImplicitConversionExpression>(value);
        Assert.Same(conversion, converted.Operator);
        Assert.Same(wide, converted.Type);
    }

    private static ExpressionNode Read(string name)
    {
        return BindingFragments.Expression(BindingFragments.Identifier(name));
    }

    private static ReturnStatementStatementNode Return(ExpressionNode value)
    {
        return new ReturnStatementStatementNode { ReturnStatement = new ReturnStatementNode { Value = value } };
    }
}