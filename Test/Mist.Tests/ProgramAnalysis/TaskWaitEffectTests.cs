using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class TaskWaitEffectTests
{
    private readonly LifetimeFragments f = new();

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void AReadonlyCallerJudgesTheProducingCallThroughNestedWaits(bool atScopeExit, bool impureProducer)
    {
        var inner = new Method("Inner", f.Task, [], new MemberModifiers { IsStatic = true, IsAsync = true })
        {
            Body = impureProducer
                ? HandBuiltModel.Block(Run(f.Call(f.Risky)), Return(Int()))
                : HandBuiltModel.Block(Return(Int())),
        };
        var call = f.Call(inner);
        var twice = new Method("Twice", f.Task, [], new MemberModifiers { IsStatic = true, IsAsync = true })
        {
            Body = atScopeExit
                ? HandBuiltModel.Block(Declare(f.Local("pending", f.Task), call), Return(Int()))
                : HandBuiltModel.Block(Return(Wait(call, f.Int32))),
        };
        var peek = new Method("Peek", f.Int32, [], new MemberModifiers { IsReadonly = true })
        {
            Body = HandBuiltModel.Block(Return(Wait(f.Call(twice), f.Int32, implicitWait: true))),
            DeclaringType = f.Sink,
        };

        var findings = f.Model.Analyze(new ReadonlyAnalyzer(), peek.Body, owner: f.Sink, member: peek);

        if(impureProducer)
        {
            AssertReadonlyRefusal("Twice", Assert.Single(findings));
        }
        else
        {
            Assert.Empty(findings);
        }

        Assert.Equal(!impureProducer, new ReadonlyInference(new FlowGraphs()).IsReadonly(twice));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void PureAndLocalBodiesCanWaitForAPureProducer(bool pure, bool atScopeExit)
    {
        var produce = new Method("Produce", f.Task, [], new MemberModifiers { IsStatic = true, IsPure = true });
        var call = f.Call(produce);
        var wait = new Method("Wait", f.Int32, [], new MemberModifiers { IsPure = pure, IsLocal = !pure })
        {
            Body = atScopeExit
                ? HandBuiltModel.Block(Declare(f.Local("pending", f.Task), call), Return(Int()))
                : HandBuiltModel.Block(Return(Wait(call, f.Int32, implicitWait: pure))),
            DeclaringType = f.Sink,
        };

        Assert.Empty(f.Model.Analyze(new PurityAnalyzer(), wait.Body, owner: f.Sink, member: wait));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ARealDropIsJudgedWhetherTheLocalHoldsTheValueOrAValueTaskThatProducesIt(bool fromTask)
    {
        var type = fromTask ? f.ValueTaskOf(f.Token) : f.Token;
        var produce = new Method("Produce", type, [], new MemberModifiers { IsStatic = true, IsPure = true });
        var peek = new Method("Peek", f.Int32, [], new MemberModifiers { IsReadonly = true })
        {
            Body = HandBuiltModel.Block(Declare(f.Local("pending", type), f.Call(produce)), Return(Int())),
            DeclaringType = f.Sink,
        };

        var finding = Assert.Single(f.Model.Analyze(new ReadonlyAnalyzer(), peek.Body, owner: f.Sink, member: peek));

        AssertReadonlyRefusal("Drop", finding);
    }

    private static void AssertReadonlyRefusal(string name, Diagnostic finding)
    {
        Assert.Equal("MIST0257", finding.Number.Value);
        Assert.StartsWith($"Cannot call '{name}' from readonly method 'Peek':", finding.Message, StringComparison.Ordinal);
    }

    private LiteralExpression Int()
    {
        return HandBuiltModel.Literal(f.Int32, 6L);
    }

    private static InvocationExpression Wait(InvocationExpression task, IMistType result, bool implicitWait = false)
    {
        var definition = (MemberType)((ConstructedType)task.Type).Definition;
        var drop = definition.MethodsList.Single(method => method.Name == "Drop");
        var receiver = new MemberAccessExpression(HandBuiltModel.Node(), task, drop.Name, result);
        return new InvocationExpression(HandBuiltModel.Node(), receiver, [], result, drop, []) { IsImplicit = implicitWait };
    }
}