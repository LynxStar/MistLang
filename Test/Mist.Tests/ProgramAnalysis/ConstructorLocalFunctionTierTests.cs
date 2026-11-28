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
/// Over hand-built constructor bodies: a local function that hands the constructor's <c>this</c> to an owned parameter is
/// refused at the hand-off (MIST0264), so a call of it is judged by what the rest of its body needs of <c>this</c>, and an
/// independent demand in that body is still reported at the call.
/// </summary>
[Trait("Tier", "2")]
public sealed class ConstructorLocalFunctionTierTests
{
    private readonly OwnedSlotFragments f = new();

    [Theory]
    [InlineData(false, ThisTier.None, new string[0])]
    [InlineData(true, ThisTier.Owned, new[] { "MIST0231" })]
    public void ACallOfALocalFunctionThatHandsThisOnIsJudgedWithoutTheRefusedHandOff(bool retires, ThisTier unhanded, string[] expected)
    {
        var take = Static("Take", f.Void, Parameter("p", f.Ticket, OwnershipKind.Owned));
        var retire = f.Method(f.Ticket, "Retire", ThisTier.Owned);
        Statement[] inner = retires ? [Run(Pass(take, This(f.Ticket))), Run(CallOn(This(f.Ticket), retire))] : [Run(Pass(take, This(f.Ticket)))];
        var k = new Method("K", f.Void, [], DeclarationFragments.Public) { Body = HandBuiltModel.Block(inner) };
        var call = new InvocationExpression(HandBuiltModel.Node(37), new MethodReferenceExpression(HandBuiltModel.Node(), k), [], f.Void, k, []);
        var make = new Constructor("Ticket", f.Void, [], DeclarationFragments.Public)
        {
            DeclaringType = f.Ticket,
            Body = HandBuiltModel.Block(new LocalFunctionStatement(k, []), Run(call)),
        };
        f.Ticket.ConstructorsList.Add(make);
        var tiers = new ThisTiers();

        Assert.Equal(ThisTier.Owned, tiers.Inferred(k));
        Assert.Equal(unhanded, tiers.Unhanded(k));
        Assert.Equal(expected, f.Model.Analyze(new TierAnalyzer(), make.Body, f.Types, owner: f.Ticket, member: make)
            .Where(found => found.Location is SourceRange { Offset: 37 }).Select(found => found.Number.Value));
    }

    private static InvocationExpression Pass(Method method, params Expression[] arguments)
    {
        return new InvocationExpression(
            HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), method), arguments, method.ReturnType, method,
            [.. method.ParametersList.Select(parameter => parameter.Type)]);
    }
}