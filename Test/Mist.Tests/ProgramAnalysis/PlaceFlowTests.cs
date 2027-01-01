using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.FactHolderFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class PlaceFlowTests
{
    private readonly FactHolderFragments f = new();

    [Theory]
    [InlineData(ByRefDirection.Out, false)]
    [InlineData(ByRefDirection.Ref, true)]
    public void OnlyOutputAcquiresAnUninitializedDestination(ByRefDirection direction, bool refused)
    {
        var local = Int(f.H, "value");
        var call = f.Free(f.Viewing(f.H.Int, direction), Read(local));
        var body = HandBuiltModel.Block(Declare(local, null), HandBuiltRefinements.Evaluate(call), HandBuiltRefinements.Evaluate(Read(local)));

        var findings = f.H.Built.Analyze(new DefiniteAssignmentAnalyzer(), body);

        Assert.Equal(refused ? ["MIST0220"] : Array.Empty<string>(), findings.Select(finding => finding.Number.Value));
    }

    [Fact]
    public void OutputStillReadsTheElementIndex()
    {
        var index = Int(f.H, "index");
        var element = f.H.At(f.H.Array(3), Read(index));
        var call = f.Free(f.Viewing(f.H.Int, ByRefDirection.Out), element);
        var body = HandBuiltModel.Block(Declare(index, null), HandBuiltRefinements.Evaluate(call));

        Assert.Equal("MIST0220", Assert.Single(f.H.Built.Analyze(new DefiniteAssignmentAnalyzer(), body)).Number.Value);
    }

    [Fact]
    public void ACompoundStoreEndsTheFreshReceiverProof()
    {
        var slot = new LocalVariable("slot", f.Pair);
        var change = new CompoundAssignmentExpression(HandBuiltModel.Node(), Read(slot), BinaryOperatorKind.Add, f.This, f.Pair, null, IncrementForm.None);
        var holders = BodyHolders.Of(HandBuiltModel.Block(Declare(slot, f.Create()), HandBuiltRefinements.Evaluate(change)));

        Assert.True(holders.Reach(Member(Read(slot), f.A)).Covers(f.A));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void AReturnedFieldUsesTheSuffixBeyondThePack(bool current, bool reaches)
    {
        var source = new LocalVariable("source", f.Pair) { Parameter = Parameter("source", f.Pair) };
        var pack = new Parameter("rest", f.Pair) { IsFlattened = true };
        var pick = f.Returning("Pick", Member(Read(source), f.A), pack, source.Parameter!);
        var call = f.Free(pick, f.Number(0), current ? f.Create() : f.This, current ? f.This : f.Create());

        Assert.Equal(reaches, BodyHolders.None.Reach(call).Covers(f.A));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AStoreThroughAReboundAliasCanRedirectTheReturnedField(bool write)
    {
        var source = new LocalVariable("source", f.Pair) { Parameter = Parameter("source", f.Pair) };
        var alias = new LocalVariable("slot", f.Pair) { IsRef = true };
        var rebind = new RefRebindStatement(HandBuiltModel.Node(), Read(alias), Read(source));
        var pick = f.Returning("Pick", [Declare(alias, f.This), rebind, write ? Set(Read(alias), f.This) : HandBuiltRefinements.Evaluate(Read(alias))], Member(Read(source), f.A), source.Parameter!);

        Assert.Equal(write, BodyHolders.None.Reach(f.Free(pick, f.Create())).Covers(f.A));
    }
}