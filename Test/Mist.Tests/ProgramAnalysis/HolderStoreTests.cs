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
/// No value owns itself (ownership-v3 Invariant 1): a store, replace or take whose value holds its target at any depth is
/// refused once, as the swap form is, and the refused store moves nothing.
/// </summary>
public sealed class HolderStoreTests
{
    private readonly OwnedSlotFragments f = new();
    private readonly ClassType link = Class("Link", new MemberModifiers { Discipline = SubstructuralDiscipline.Linear });
    private readonly ClassType pair = Class("Pair", new MemberModifiers { Discipline = SubstructuralDiscipline.Linear });
    private readonly Field next;
    private readonly Field inner;
    private readonly Field back;

    public HolderStoreTests()
    {
        next = Hold(link, "Next", link);
        inner = Hold(pair, "In", link);
        back = Hold(link, "Back", pair);
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("the holder itself", true)]
    [InlineData("the holder through a conversion", true)]
    [InlineData("the holder of the holder", true)]
    [InlineData("this into a field of this", true)]
    [InlineData("this into a bare field", true)]
    [InlineData("the holder through a selection", true)]
    [InlineData("the holder through a ref alias", true)]
    [InlineData("a clone of the holder", false)]
    [InlineData("another local", false)]
    [InlineData("a field of the holder", false)]
    public void AStoreOfTheHolderOfItsTargetIsFound(string stored, bool found)
    {
        var a = Local("a", link, OwnershipKind.Owned);
        var b = Local("b", link, OwnershipKind.Owned);
        var p = Local("p", pair, OwnershipKind.Owned);
        var alias = new LocalVariable("r", link) { IsRef = true };
        (var target, var value) = stored switch
        {
            "the holder itself" => ((Expression)Access(Ref(a), next), (Expression)Ref(a)),
            "the holder through a conversion" => (Access(Ref(a), next), new ImplicitConversionExpression(HandBuiltModel.Node(), Ref(a), link, [])),
            "the holder of the holder" => (Access(Access(Ref(p), inner), back), Ref(p)),
            "this into a field of this" => (Access(This(link), next), This(link)),
            "this into a bare field" => (Read(next), This(link)),
            "the holder through a selection" => (Access(Ref(a), next), new CoalesceExpression(HandBuiltModel.Node(), Ref(b), Ref(a), link)),
            "the holder through a ref alias" => (Access(Ref(alias), next), Ref(a)),
            "a clone of the holder" => (Access(Ref(a), next), new CloneExpression(HandBuiltModel.Node(), Ref(a))),
            "another local" => (Access(Ref(a), next), Ref(b)),
            _ => (Access(Ref(a), next), Access(Access(Ref(a), next), next)),
        };

        Assert.Equal(found, ExchangeDecision.HolderStored(target, value, LocalOwnership.Empty, local => ReferenceEquals(local, alias) ? Ref(a) : null) is not null);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("a store", true)]
    [InlineData("a replace", true)]
    [InlineData("a store", false)]
    [InlineData("a replace", false)]
    public void AStoreOrReplaceOfTheHolderIsRefusedAndMovesTheHolder(string store, bool ofTheHolder)
    {
        var a = Local("a", link, OwnershipKind.Owned);
        var b = Local("b", link, OwnershipKind.Owned);
        var old = Local("old", link, OwnershipKind.Owned);
        var see = Static("See", f.Void, Parameter("l", link, OwnershipKind.Frozen));
        var value = ofTheHolder ? Ref(a) : Ref(b);
        Statement write = store == "a replace"
            ? Declare(old, new ReplaceExpression(HandBuiltModel.Node(37), Access(Ref(a), next), value, link))
            : Run(new AssignmentExpression(HandBuiltModel.Node(37), Access(Ref(a), next), value, link));
        var body = HandBuiltModel.Block(Declare(a, New(link)), Declare(b, New(link)), write, Run(Call(see, Ref(a))));

        var found = new IProgramAnalyzer[] { new ExchangeAnalyzer(), new OwnershipAnalyzer() }.SelectMany(analyzer => f.Model.Analyze(analyzer, body)).ToList();
        Assert.Equal(ofTheHolder ? ["MIST0583", "MIST0227"] : [], found.Select(diagnostic => diagnostic.Number.Value));
        Assert.All(found.Take(1), diagnostic => Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AStoreIntoATupleLiteralIsLeftToTheRuleThatRefusesTheTarget()
    {
        var a = Local("a", link, OwnershipKind.Owned);
        var k = Local("k", f.Int32);
        var pairType = Tuple(link, f.Int32);
        var assignment = new AssignmentExpression(
            HandBuiltModel.Node(37), Literal(pairType, Access(Ref(a), next), Ref(k)), Literal(pairType, Ref(a), HandBuiltModel.Literal(f.Int32, 1L)), pairType);

        Assert.Empty(f.Model.Analyze(new ExchangeAnalyzer(), HandBuiltModel.Block(Declare(a, New(link)), Declare(k, HandBuiltModel.Literal(f.Int32, 0L)), Run(assignment))));
    }
}