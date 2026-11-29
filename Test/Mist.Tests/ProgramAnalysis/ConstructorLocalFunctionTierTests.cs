using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// Over hand-built constructor bodies: a local function's body is judged against the constructor's <c>this</c>, so a demand
/// in it, however deeply the local functions nest, is reported where it is made, the call of the local function is judged
/// at the tier the function needs (MIST0231), and the capture (MIST0269) does not report it again. A local function of a
/// member that takes <c>this</c> owned still may not spend it.
/// </summary>
[Trait("Tier", "2")]
public sealed class ConstructorLocalFunctionTierTests
{
    private const int RetireAt = 52;

    private readonly OwnedSlotFragments f = new();

    [Theory]
    [InlineData(false, false, new[] { "MIST0231@0" })]
    [InlineData(true, false, new[] { "MIST0231@52", "MIST0231@0" })]
    [InlineData(false, true, new[] { "MIST0231@0" })]
    [InlineData(true, true, new[] { "MIST0231@52", "MIST0231@0" })]
    public void ADemandInAConstructorsLocalFunctionIsReportedWhereItIsMadeAndAtTheCall(bool retires, bool nested, string[] expected)
    {
        var make = Constructor(Functions(retires, nested));

        Assert.Equal(expected, Found(new TierAnalyzer(), make));
        Assert.Equal(retires ? ["MIST0269@52"] : [], Found(new EscapeAnalyzer(), make));
    }

    [Fact]
    public void AMemberThatTakesThisOwnedStillMayNotSpendItInALocalFunction()
    {
        var member = f.Body(f.Ticket, "Spend", ThisTier.Owned, Functions(retires: true, nested: false));

        Assert.Equal(["MIST0269@52"], f.Model.Analyze(new EscapeAnalyzer(), member.Body, f.Types, owner: f.Ticket, member: member).Select(Shown));
    }

    private Statement[] Functions(bool retires, bool nested)
    {
        var take = Static("Take", f.Void, Parameter("p", f.Ticket, OwnershipKind.Owned));
        var retire = f.Method(f.Ticket, "Retire", ThisTier.Owned);
        Statement[] inner = retires ? [Run(Pass(take, This(f.Ticket))), Run(CallOn(This(f.Ticket), retire, RetireAt))] : [Run(Pass(take, This(f.Ticket)))];
        var k = new Method("K", f.Void, [], DeclarationFragments.Public) { Body = HandBuiltModel.Block(inner) };
        if(!nested)
        {
            return [new LocalFunctionStatement(k, []), Run(Local(k))];
        }

        var outer = new Method("L", f.Void, [], DeclarationFragments.Public) { Body = HandBuiltModel.Block(Run(Local(k))) };
        return [new LocalFunctionStatement(k, []), new LocalFunctionStatement(outer, []), Run(Local(outer))];
    }

    private Constructor Constructor(Statement[] statements)
    {
        var make = new Constructor("Ticket", f.Void, [], DeclarationFragments.Public)
        {
            DeclaringType = f.Ticket,
            Body = HandBuiltModel.Block(statements),
        };
        f.Ticket.ConstructorsList.Add(make);
        return make;
    }

    private IEnumerable<string> Found(IProgramAnalyzer analyzer, Constructor make)
    {
        return f.Model.Analyze(analyzer, make.Body, f.Types, owner: f.Ticket, member: make).Select(Shown);
    }

    private static string Shown(Diagnostic found)
    {
        return $"{found.Number.Value}@{(found.Location as SourceRange)?.Offset}";
    }

    private InvocationExpression Local(Method function)
    {
        return new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), function), [], f.Void, function, []);
    }

    private static InvocationExpression Pass(Method method, params Expression[] arguments)
    {
        return new InvocationExpression(
            HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), method), arguments, method.ReturnType, method,
            [.. method.ParametersList.Select(parameter => parameter.Type)]);
    }
}