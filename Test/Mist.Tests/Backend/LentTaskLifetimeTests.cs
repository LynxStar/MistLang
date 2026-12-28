using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Backend;

/// <summary>
/// A task passed in is its caller's to await (structured-concurrency 7.7), and one stored in a parameter is the body's.
/// </summary>
[Trait("Tier", "2")]
public sealed class LentTaskLifetimeTests
{
    private readonly LifetimeFragments f = new();

    [Fact]
    public void AValueTaskIsNeverRecorded()
    {
        var local = f.Local("v", f.ValueTask);
        var lending = Lending(Ref(local), Started("Second"));

        Assert.Empty(ReplacedTasks.Owed(new FlowGraphs(), Declare(local, Started("First", f.ValueTask)), [Run(lending)], LifetimeRelease.AtExit));
        Assert.False(ReplacedTasks.OwesLast(local, local.Type, [Run(lending)], LifetimeRelease.None));
    }

    [Fact]
    public void AParameterOfALocalFunctionStartsWithNothingOwed()
    {
        var parameter = new Parameter("p", f.Task);
        var body = HandBuiltModel.Block(Run(Store(parameter, Started("First"))));
        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(new LocalFunctionStatement(f.Function("Keep", body, parameter), [new LocalVariable("p", f.Task) { Parameter = parameter }])));

        Assert.Equal(LifetimeRelease.Guarded, plan.ReleaseOf(parameter));
        Assert.Equal(Holding.Unowned, plan.EntryOf(parameter));
    }

    private static AssignmentExpression Store(Parameter parameter, Expression value)
    {
        return new AssignmentExpression(HandBuiltModel.Node(), Ref(parameter), value, parameter.Type);
    }

    private InvocationExpression Lending(Expression lent, Expression next, ByRefDirection direction = ByRefDirection.Ref)
    {
        var slot = new Parameter("slot", lent.Type, new ParameterModifier { IsRef = direction is not ByRefDirection.None, Direction = direction });
        var stored = new Parameter("next", next.Type);
        return Called("Swap", f.Void, [slot, stored], direction is ByRefDirection.Ref ? HandBuiltModel.Block(Run(Store(slot, Ref(stored)))) : null, lent, next);
    }

    private InvocationExpression Started(string name, IMistType? type = null)
    {
        return Called(name, type ?? f.Task, [], body: null);
    }

    private InvocationExpression Called(string name, IMistType type, Parameter[] parameters, Block? body, params Expression[] arguments)
    {
        var method = new Method(name, type, [.. parameters], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink, Body = body };
        return new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), method), arguments, type, method,
            [.. parameters.Select(parameter => parameter.Type)])
        {
            InAsyncContext = true,
        };
    }
}