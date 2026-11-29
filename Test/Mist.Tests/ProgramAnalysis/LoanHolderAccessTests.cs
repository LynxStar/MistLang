using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// A loan never conflicts with an access made through the local that holds it, and a use of the lender itself while a
/// borrowed loan of it is outstanding is one mistake, reported once.
/// </summary>
[Trait("Tier", "2")]
public sealed class LoanHolderAccessTests
{
    private readonly OwnedSlotFragments f = new();

    [Theory]
    [InlineData("an inferred copy of the parameter", new string[0])]
    [InlineData("a declared borrowed lease of the parameter", new string[0])]
    [InlineData("the parameter while a lease of it is read later", new[] { "MIST0229", "MIST0229" })]
    public void LendingTheSlotOfAFieldThroughTheLeaseThatHoldsItConflictsWithNoLoanOfIt(string through, string[] expected)
    {
        var c = Bound(Parameter("c", f.Rig, OwnershipKind.Borrowed));
        var d = through == "an inferred copy of the parameter" ? Local("d", f.Rig, infers: true) : Local("d", f.Rig, OwnershipKind.Borrowed);
        var turn = Static("Turn", f.Void, Parameter("e", f.Engine, OwnershipKind.Borrowed, isRef: true));
        var look = Static("Look", f.Void, Parameter("r", f.Rig, OwnershipKind.Frozen));
        Statement[] statements = through == "the parameter while a lease of it is read later"
            ? [Declare(d, Ref(c)), Run(Call(turn, Access(Ref(c), f.First, 37))), Run(Call(look, Ref(d)))]
            : [Declare(d, Ref(c)), Run(Call(turn, Access(Ref(d), f.First, 37)))];
        var body = HandBuiltModel.Block(statements);
        FlowGraphs.Shared.Register(body);

        var found = f.Model.Analyze(new OwnershipAnalyzer(), body);
        Assert.True(expected.SequenceEqual(found.Select(diagnostic => diagnostic.Number.Value)), string.Join(" | ", found.Select(diagnostic => diagnostic.Message)));
    }

    [Theory]
    [InlineData("passes it to an owner")]
    [InlineData("drops it")]
    public void UsingTheLenderWhileABorrowedLoanOfItIsOutstandingIsOneReport(string use)
    {
        var drop = new Method("Drop", f.Void, [], DeclarationFragments.Public) { DeclaringType = f.Engine };
        f.Engine.MethodsList.Add(drop);
        var o = Local("o", f.Engine, OwnershipKind.Owned);
        var b = Local("b", f.Engine, OwnershipKind.Borrowed);
        var take = Static("Take", f.Void, Parameter("e", f.Engine, OwnershipKind.Owned));
        var look = Static("Look", f.Void, Parameter("e", f.Engine, OwnershipKind.Frozen));
        var used = use == "drops it" ? CallOn(Ref(o, 37), drop, 37) : Call(take, Ref(o, 37));
        var body = HandBuiltModel.Block(Declare(o, New(f.Engine)), Declare(b, Ref(o)), Run(used), Run(Call(look, Ref(b))));
        FlowGraphs.Shared.Register(body);

        var found = f.Model.Analyze(new OwnershipAnalyzer(), body);

        Assert.Equal(["MIST0229"], found.Select(diagnostic => diagnostic.Number.Value));
        Assert.Contains("Cannot access 'o'", found[0].Message, StringComparison.Ordinal);
    }

    private static InvocationExpression Call(Method method, params Expression[] arguments)
    {
        return new InvocationExpression(
            HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), method), arguments, method.ReturnType, method,
            [.. method.ParametersList.Select(parameter => parameter.Type)]);
    }
}