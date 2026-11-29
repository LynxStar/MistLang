using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// A <c>with</c> binding declared in a loop body is created and released within one iteration; a local function that reaches a
/// move of <c>this</c> through another is that one move; an exchange whose operands are refused for one reason through one root
/// is one report.
/// </summary>
public sealed class OneReportPerMistakeFlowTests
{
    private readonly OwnedSlotFragments f = new();

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(true, null)]
    [InlineData(false, "MIST0228")]
    public void AWithBindingDeclaredInALoopBodyIsNoMoveInsideTheLoop(bool fresh, string? expected)
    {
        var outer = Local("outer", f.Ticket, OwnershipKind.Owned);
        var t = Local("t", f.Ticket);
        var scope = new WithBlockStatement(fresh ? New(f.Ticket) : Ref(outer, 37), HandBuiltModel.Block(), t);
        var loop = new WhileStatement(Ref(Local("go", f.Model.Type("Boolean"))), HandBuiltModel.Block(scope));

        var found = f.Model.Analyze(new OwnershipAnalyzer(), HandBuiltModel.Block(Declare(outer, New(f.Ticket)), loop));
        Assert.Equal(expected is null ? [] : [expected], found.Select(diagnostic => diagnostic.Number.Value));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false)]
    [InlineData(true)]
    public void StoringAWithBindingInAnOuterOwnedLocalIsAMoveOfTheInstalledValueOnEveryPassOfALoop(bool loop)
    {
        var d = Local("d", f.Engine, OwnershipKind.Owned);
        var x = new LocalVariable("x", f.Engine) { IsContextBound = true };
        Statement store = Run(Assign(Ref(d), Ref(x, 37)));
        var inside = loop ? new WhileStatement(Ref(Local("go", f.Model.Type("Boolean"))), HandBuiltModel.Block(store)) : store;
        var body = HandBuiltModel.Block(Declare(d, New(f.Engine)), new WithBlockStatement(New(f.Engine), HandBuiltModel.Block(inside), x));

        var found = f.Model.Analyze(new OwnershipAnalyzer(), body);

        Assert.Contains(found, diagnostic => diagnostic.Number.Value == "MIST0479" && Assert.IsType<SourceRange>(diagnostic.Location).Offset == 37);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("hands this on", true)]
    [InlineData("calls one that hands this on", true)]
    [InlineData("calls one that reads this", false)]
    public void ALocalFunctionCallMovesThisWhenItReachesAHandOffThroughAnother(string body, bool moves)
    {
        var take = Static("Take", f.Void, Parameter("p", f.Pass, OwnershipKind.Owned));
        var look = Static("Look", f.Void, Parameter("p", f.Pass, OwnershipKind.Frozen));
        var hands = LocalFunction("K", Run(FieldLeaseFragments.Pass(take, This(f.Pass))));
        var reads = LocalFunction("R", Run(FieldLeaseFragments.Pass(look, This(f.Pass))));
        var called = body switch
        {
            "hands this on" => hands,
            "calls one that hands this on" => LocalFunction("K2", Run(Bare(hands))),
            _ => LocalFunction("R2", Run(Bare(reads))),
        };

        Assert.Equal(moves, OwnershipFlow.Consumes(Bare(called), new ThisTiers()));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("one call", new string[0])]
    [InlineData("two calls", new[] { "MIST0227" })]
    public void ALocalFunctionCallingAnotherThatMovesThisCapturesNothing(string calling, string[] expected)
    {
        var take = Static("Take", f.Void, Parameter("p", f.Pass, OwnershipKind.Owned));
        var hands = LocalFunction("K", Run(FieldLeaseFragments.Pass(take, This(f.Pass))));
        var calls = LocalFunction("K2", Run(Bare(hands)));
        Statement[] uses = calling == "one call" ? [Run(Bare(calls))] : [Run(Bare(calls)), Run(Bare(calls, 37))];
        var member = f.Body(f.Pass, "M", ThisTier.Owned, [Declaration(hands), Declaration(calls), .. uses]);

        var found = new IProgramAnalyzer[] { new EscapeAnalyzer(), new OwnershipAnalyzer() }.SelectMany(analyzer => f.Model.Analyze(analyzer, member.Body!, member: member)).ToList();
        Assert.Equal(expected, found.Select(diagnostic => diagnostic.Number.Value));
        Assert.All(found, diagnostic => Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("a swap")]
    [InlineData("a take")]
    public void AnExchangeThroughAFrozenParameterIsOneReport(string exchange)
    {
        var holder = Class("Holder", new MemberModifiers { IsOwned = true });
        var optional = new UnionType([f.Engine, f.Void]);
        var first = Hold(holder, "First", exchange == "a swap" ? f.Engine : optional);
        var second = Hold(holder, "Second", exchange == "a swap" ? f.Engine : optional);
        var c = Bound(Parameter("c", holder, OwnershipKind.Frozen));
        Expression operation = exchange == "a swap"
            ? new SwapExpression(HandBuiltModel.Node(), Access(Ref(c), first, 37), Access(Ref(c), second), f.Engine)
            : new AssignmentExpression(HandBuiltModel.Node(), Access(Ref(c), first, 37), new ReplaceExpression(HandBuiltModel.Node(), Access(Ref(c), second), new DefaultExpression(HandBuiltModel.Node(), optional), optional, isTake: true), optional);

        var found = f.Model.Analyze(new ExchangeAnalyzer(), HandBuiltModel.Block(Run(operation)));
        Assert.Equal("MIST0576", Assert.Single(found).Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(found[0].Location).Offset);
    }

    private static Method LocalFunction(string name, params Statement[] body)
    {
        return new Method(name, new OwnedSlotFragments().Void, [], DeclarationFragments.Public) { Body = HandBuiltModel.Block(body) };
    }

    private static LocalFunctionStatement Declaration(Method function)
    {
        return new LocalFunctionStatement(function, []);
    }

    private static InvocationExpression Bare(Method method, int offset = 0)
    {
        return new InvocationExpression(HandBuiltModel.Node(offset), new MethodReferenceExpression(HandBuiltModel.Node(offset), method), [], method.ReturnType, method, []);
    }
}