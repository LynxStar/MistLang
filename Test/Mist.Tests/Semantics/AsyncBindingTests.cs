using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class AsyncBindingTests
{
    [Theory]
    [InlineData("var x = Helpers.ComputeAsync();", true, true)]
    [InlineData("var x = await Helpers.ComputeAsync();", false, false)]
    [InlineData("func<Task<int>> f = async () => await Helpers.ComputeAsync();", false, true)]
    [InlineData("var b = async { return await Helpers.ComputeAsync(); };", false, true)]
    public void ACallRecordsWhetherItIsBoundInAnAsyncContext(string statement, bool isAsync, bool inAsync)
    {
        var fragments = new BindingFragments();
        var taskDefinition = fragments.Built.Type("Task<>");
        var result = CallFragments.Parameter(taskDefinition, "T");
        var drop = new Method("Drop", result, [], DeclarationFragments.Public with { IsIntrinsic = true }) { DeclaringType = taskDefinition };
        taskDefinition.MethodsList.Add(drop);
        fragments.Register(taskDefinition);

        var helpers = HandBuiltModel.Class("Helpers");
        fragments.Register(helpers);
        var task = fragments.Built.Interner.GetOrCreateConstructedType(taskDefinition, [fragments.Built.Type("Int32")]);
        var compute = new Method("ComputeAsync", task, [], DeclarationFragments.Public with { IsStatic = true, IsAsync = true })
        {
            DeclaringType = helpers,
        };
        helpers.MethodsList.Add(compute);

        var voidType = fragments.Built.Type("Void");
        var run = new Method("Run", isAsync ? fragments.Built.Interner.GetOrCreateConstructedType(taskDefinition, [voidType]) : voidType, [],
            DeclarationFragments.Public with { IsStatic = true, IsAsync = isAsync })
        {
            Scope = fragments.Types,
            Body = new Block(ParsedSyntax.Block($"{{ {statement} }}")),
        };

        BodyBinder.BindDelegate(run, fragments.Builder);

        Assert.Empty(fragments.Errors());
        var local = Assert.IsType<LocalDeclarationStatement>(Assert.Single(run.Body!.Statements));
        var value = local.Initializer switch
        {
            LambdaExpression lambda => lambda.Result,
            AsyncBlockExpression block => Assert.IsType<ReturnStatement>(Assert.Single(block.Body.Statements)).Value,
            var other => other,
        };
        var invocation = Assert.IsType<InvocationExpression>(value);
        var call = Assert.IsType<InvocationExpression>(TaskResult.Dropped(invocation) ?? invocation);

        Assert.Same(compute, call.Method);
        Assert.Equal(inAsync, call.InAsyncContext);
    }
}