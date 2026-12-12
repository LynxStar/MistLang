using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class ConditionalTaskStatementDecisionTests
{
    [Theory]
    [InlineData("Task<>", "Int32", true, false, true)]
    [InlineData("Task<>", "Void", true, false, true)]
    [InlineData("ValueTask<>", "Int32", true, false, true)]
    [InlineData("Task<>", "Int32", true, true, false)]
    [InlineData("Task<>", "Int32", false, false, false)]
    [InlineData("Other<>", "Int32", true, false, false)]
    public void ImmediateConditionalCompletionRequiresATaskCallInASyncBody(
        string taskName, string resultName, bool conditional, bool inAsyncContext, bool expected)
    {
        var node = HandBuiltModel.Node();
        var unit = new ClassType("Void", "Standard", new Scope(null), null, null);
        var host = new ClassType("Host", "Example", new Scope(null), null, null);
        var result = new ClassType(resultName, "Standard", new Scope(null), null, null);
        var taskDefinition = new ClassType(taskName, "Standard", new Scope(null), null, null);
        var task = new ConstructedType(taskDefinition, [result]);
        var method = new Method("Run", task, [], new MemberModifiers { IsAsync = true }) { DeclaringType = host };
        var receiver = HandBuiltModel.Literal(new UnionType([unit, host]));
        var callType = conditional ? (MistType)new UnionType([unit, task]) : task;
        var access = new MemberAccessExpression(node, receiver, method.Name, callType, isConditional: conditional);
        var call = new InvocationExpression(node, access, [], callType, method, [])
        {
            InAsyncContext = inAsyncContext,
        };

        Assert.Equal(expected, DropInsertion.CompletesConditionalTaskImmediately(call));
    }
}