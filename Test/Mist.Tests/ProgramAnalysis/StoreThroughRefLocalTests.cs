using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LendFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// A store through a <c>ref</c> local has the verdict of the same store written to what the ref local names, however many ref
/// locals stand between (ownership-v3 Requirement 9.4): into a lease a fresh value is MIST0568 once, and another lease or an
/// owned value is lent to it.
/// </summary>
[Trait("Tier", "2")]
public sealed class StoreThroughRefLocalTests
{
    private readonly LendFragments f = new();

    public static TheoryData<string, string, int> Cells()
    {
        var cells = new TheoryData<string, string, int>();
        foreach(var referent in new[] { "borrowed parameter", "frozen parameter", "borrowed local", "frozen local", "pattern variable" })
        {
            foreach(var value in new[] { "fresh", "lease", "owned" })
            {
                foreach(var hops in new[] { 0, 1, 2 })
                {
                    cells.Add(referent, value, hops);
                }
            }
        }

        return cells;
    }

    [Theory]
    [MemberData(nameof(Cells))]
    public void AStoreThroughARefLocalHasTheVerdictOfTheSameStoreWrittenToWhatItNames(string referent, string value, int hops)
    {
        var (body, method) = Program(referent, value, hops);
        IProgramAnalyzer[] analyzers = [new OwnershipAnalyzer(), new TierInferenceAnalyzer(), new SlotMoveAnalyzer(), new HandOutAnalyzer(), new TierAnalyzer()];

        var found = analyzers.SelectMany(analyzer => f.Analyze(analyzer, body, f.Box, method)).ToList();

        if(value == "fresh")
        {
            var diagnostic = Assert.Single(found);
            Assert.Equal("MIST0568", diagnostic.Number.Value);
            Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset);
        }
        else
        {
            Assert.Empty(found);
        }
    }

    private (Block Body, Method Method) Program(string referent, string stored, int hops)
    {
        var x = Parameter("x", f.Box, Tier(referent == "frozen parameter" ? "frozen" : "borrowed"));
        var z = Parameter("z", f.Box, Tier("borrowed"));
        var before = new List<Statement>();
        var owner = new LocalVariable("a", f.Box) { Ownership = OwnershipKind.Owned };
        var c = new LocalVariable("c", f.Box) { Ownership = OwnershipKind.Owned };
        before.Add(Declare(owner, Fresh(f.Box)));
        before.Add(Declare(c, Fresh(f.Box)));

        var named = x;
        LocalVariable? bound = null;
        switch(referent)
        {
            case "borrowed local" or "frozen local":
                named = new LocalVariable("y", f.Box) { Ownership = referent == "borrowed local" ? OwnershipKind.Borrowed : OwnershipKind.Frozen };
                before.Add(Declare(named, Ref(owner)));
                break;
            case "pattern variable":
                bound = new LocalVariable("y", f.Box) { InfersOwnership = true };
                named = bound;
                break;
        }

        var inner = new List<Statement>();
        Expression written = Ref(named);
        for(var hop = 0; hop < hops; hop++)
        {
            var alias = new LocalVariable($"r{hop}", f.Box) { IsRef = true, Referent = written };
            inner.Add(Declare(alias, written));
            written = Ref(alias);
        }

        Expression value = stored switch
        {
            "fresh" => Fresh(f.Box, offset: 37),
            "lease" => Ref(z, 37),
            _ => Ref(c, 37),
        };
        inner.Add(Run(Store(written, value)));

        Statement taking = HandBuiltModel.Block([.. inner]);
        if(bound is not null)
        {
            var test = new IsPatternExpression(HandBuiltModel.Node(), Ref(x), new TypeTestPattern(HandBuiltModel.Node(), f.Box, bound), f.Model.Type("Boolean"));
            taking = new IfStatement(test, HandBuiltModel.Block([.. inner]), null);
        }

        var body = HandBuiltModel.Block([.. before, taking]);
        var method = new Method("Keep", f.Model.Type("Void"), [x.Parameter!, z.Parameter!], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = f.Box,
            Body = body,
        };
        f.Box.MethodsList.Add(method);
        return (body, method);
    }
}