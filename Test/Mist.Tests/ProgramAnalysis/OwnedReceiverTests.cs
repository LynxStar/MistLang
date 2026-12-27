using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// A <c>with owned</c> call takes its receiver as an <c>owned</c> parameter is taken (owned-fields Requirement
/// 17.13), so the value is dropped once: by the member, or by the caller where the call never began.
/// </summary>
public sealed class OwnedReceiverTests
{
    private readonly LifetimeFragments f = new();

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("owned", true)]
    [InlineData("borrowed", false)]
    [InlineData("static", false)]
    [InlineData("drop", false)]
    [InlineData("affine", false)]
    [InlineData("local function", false)]
    public void AMemberOwnsItsReceiverWhereItIsWrittenOwnedOnALinearType(string shape, bool owns)
    {
        var method = shape switch
        {
            "borrowed" => Member(HandBuiltModel.Block(), ThisTier.Borrowed),
            "static" => new Method("Close", f.Void, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Token, DeclaredThisTier = ThisTier.Owned },
            "drop" => f.Token.MethodsList.Single(method => method.Name == "Drop"),
            "affine" => new Method("Close", f.Void, [], default) { DeclaringType = f.Once, DeclaredThisTier = ThisTier.Owned },
            "local function" => new Method("Close", f.Void, [], default) { DeclaredThisTier = ThisTier.Owned },
            _ => Member(HandBuiltModel.Block()),
        };

        Assert.Equal(owns, OwnedReceivers.Of(new FlowGraphs(), method) is not null);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("kept", "AtExit")]
    [InlineData("returned", "None")]
    [InlineData("handed on", "None")]
    [InlineData("dropped", "None")]
    [InlineData("taken by a sibling", "None")]
    [InlineData("taken by an implied sibling", "None")]
    [InlineData("returned on one path", "Guarded")]
    [InlineData("taken by a local function", "Guarded")]
    public void TheMemberReleasesItsReceiverOnEveryWayOutThatStillHoldsIt(string body, string release)
    {
        var sibling = Member(HandBuiltModel.Block());
        var taken = new Method("Inner", f.Void, [], default) { Body = HandBuiltModel.Block(Run(f.Call(f.Take, This()))) };
        var method = Member(body switch
        {
            "returned" => HandBuiltModel.Block(Return(This())),
            "handed on" => HandBuiltModel.Block(Run(f.Call(f.Take, This()))),
            "dropped" => HandBuiltModel.Block(Run(DropOf(This()))),
            "taken by a sibling" => HandBuiltModel.Block(Run(Calls(sibling, This()))),
            "taken by an implied sibling" => HandBuiltModel.Block(Run(
                new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), sibling), [], f.Void, sibling, []))),
            "returned on one path" => HandBuiltModel.Block(f.If(HandBuiltModel.Block(Return(This())))),
            "taken by a local function" => HandBuiltModel.Block(new LocalFunctionStatement(taken, [])),
            _ => HandBuiltModel.Block(Run(f.Call(f.Risky))),
        });
        var plan = LocalLifetimes.Plan(new FlowGraphs(), method.Body!, method);

        Assert.Equal(release, plan.ReleaseOf(OwnedReceivers.Of(new FlowGraphs(), method)!.Value.Owner).ToString());
        Assert.Equal(release != "None", PurityJudge.ExitDrops(new FlowGraphs(), method.Body!, method).Any(exit => exit.Name == "this"));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void TheLoweringOfAMemberEndsItsReceiverInAFinallyAndNamesTheHandoffOfAnImpliedOne()
    {
        var sibling = Member(HandBuiltModel.Block(), name: "Finish");
        var implied = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), sibling), [], f.Void, sibling, []);

        var kept = EmittedMethod(Member(HandBuiltModel.Block(Run(f.Call(f.Risky)))));
        var handed = EmittedMethod(Member(HandBuiltModel.Block(f.If(HandBuiltModel.Block(Run(implied))))));

        Assert.EndsWith("finally\n{\n    this.Drop();\n}", kept);
        Assert.Contains("MistOwnership.Handed(this, ref __e1).Finish();", handed, StringComparison.Ordinal);
        Assert.EndsWith("finally\n{\n    if (__e1)\n    {\n        this.Drop();\n    }\n}", handed);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void TheCallerKeepsAFreshReceiverUntilTheLastArgumentThatMayFailHasRun()
    {
        var made = f.New(1);
        var later = f.Call(f.Risky);
        var consume = Member(HandBuiltModel.Block(), parameters: new Parameter("n", f.Int32));
        var body = HandBuiltModel.Block(Run(Calls(consume, made, later)));
        var plan = LocalLifetimes.Plan(new FlowGraphs(), body);
        using var active = LifetimeLowering.Enter(plan);

        var emitted = Emitted(body);

        Assert.True(plan.HoldsOperand(made));
        Assert.Equal([new LifetimeMark(made, Owned: false, AtArgument: true)], plan.MarksAfter(later, atArgument: true));
        Assert.Contains("MistOwnership.Taken(__e1 = new Token(1), ref __e2).Close(MistOwnership.Handed<int>(Sink.Risky(), ref __e2));", emitted, StringComparison.Ordinal);
        Assert.EndsWith("finally\n{\n    if (__e2)\n    {\n        __e1.Drop();\n    }\n}", emitted);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false, "None")]
    [InlineData(true, "Guarded")]
    public void ANamedReceiverIsNoLongerTheCallersOnceTheCallHasBegun(bool mayFail, string release)
    {
        var named = f.Local("named");
        var consume = Member(HandBuiltModel.Block(), parameters: new Parameter("n", f.Int32));
        Expression argument = mayFail ? f.Call(f.Risky) : HandBuiltModel.Literal(f.Int32, 1);
        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(Declare(named, f.New(1)), Run(Calls(consume, Ref(named), argument))));

        Assert.Equal(release, plan.ReleaseOf(named).ToString());
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false)]
    [InlineData(true)]
    public void ASelectedReceiverIsHeldAtTheLeafThatWasChosen(bool mayFail)
    {
        var first = f.New(1);
        var second = f.New(2);
        var consume = Member(HandBuiltModel.Block(), parameters: new Parameter("n", f.Int32));
        Expression argument = mayFail ? f.Call(f.Risky) : HandBuiltModel.Literal(f.Int32, 1);
        var call = Calls(consume, f.Selected("switch", first, second), argument);
        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(Run(call)));

        Assert.Equal(mayFail ? [first, second] : [], HeldOperands.Of(new FlowGraphs(), call));
        Assert.Equal((mayFail, mayFail), (plan.HoldsOperand(first), plan.HoldsOperand(second)));
        Assert.Equal(mayFail ? 2 : 0, plan.MarksAfter(argument, atArgument: true).Count);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("receiver")]
    [InlineData("argument")]
    public void AnOnlyArmsOwnBindingIsHandedOnInsideTheArm(string role)
    {
        var binding = f.Local("selected", ownership: OwnershipKind.Owned);
        var single = new SwitchExpression(HandBuiltModel.Node(), f.New(1),
            [new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), f.Token, binding), null, Ref(binding))], f.Token);
        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(Run(role == "receiver" ? Calls(Member(HandBuiltModel.Block()), single) : f.Call(f.Take, single))));

        Assert.Equal(LifetimeRelease.None, plan.ReleaseOf(binding));
    }

    private ThisExpression This()
    {
        return new ThisExpression(HandBuiltModel.Node(), f.Token);
    }

    private Method Member(Block body, ThisTier tier = ThisTier.Owned, string name = "Close", params Parameter[] parameters)
    {
        return new Method(name, f.Void, [.. parameters], default)
        {
            DeclaringType = f.Token,
            DeclaredThisTier = tier,
            Body = body,
            DeclarationNode = HandBuiltModel.Node(),
        };
    }

    private InvocationExpression Calls(Method method, Expression receiver, params Expression[] arguments)
    {
        var callee = new MemberAccessExpression(HandBuiltModel.Node(), receiver, method.Name, f.Void);
        return new InvocationExpression(HandBuiltModel.Node(), callee, arguments, f.Void, method, [.. method.ParametersList.Select(parameter => parameter.Type)]);
    }
}