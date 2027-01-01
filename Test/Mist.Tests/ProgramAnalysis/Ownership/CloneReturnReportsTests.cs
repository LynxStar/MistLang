using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;
using static Mist.Tests.Helpers.ReportFragments;

namespace Mist.Tests.ProgramAnalysis.Ownership;

public sealed class CloneReturnReportsTests
{
    [Theory]
    [InlineData("Clone", false, true)]
    [InlineData("Clone", true, false)]
    [InlineData("Read", false, false)]
    [Trait("Tier", "1")]
    public void AnUnfreshReturnIsReportedForAnOrdinaryTypesClone(string name, bool owned, bool reports)
    {
        var r = new ReportFragments();
        var type = owned ? r.Engine : r.Gauge;
        var clone = new Method(name, type, [], default) { DeclaringType = type };
        var returned = Ref(r.Local("shared", type: type), 18);

        var findings = OwnershipReports.CloneReturns(clone, [returned], r.View());

        if(reports)
        {
            var found = Assert.Single(findings);

            Assert.Equal("MIST0543", found.Descriptor.Number.Value);
            Assert.Same(returned.Node, found.At);
            Assert.Equal(["Clone", "Gauge", "the return reads local 'shared'"], Args(found));
        }
        else
        {
            Assert.Empty(findings);
        }
    }

    [Theory]
    [InlineData("this", "the caller still holds the receiver")]
    [InlineData("parameter", "parameter 'source' holds a value from the caller")]
    [InlineData("field", "the return reads field 'V'")]
    [InlineData("call", "'Make' is not proved to return a fresh value at every return")]
    [Trait("Tier", "1")]
    public void EachUnfreshReturnSaysWhyItIsNotFresh(string returns, string reason)
    {
        var r = new ReportFragments();
        var clone = new Method("Clone", r.Gauge, [], default) { DeclaringType = r.Gauge };
        Expression returned = returns switch
        {
            "this" => new ThisExpression(Node(18), r.Gauge),
            "parameter" => Ref(new LocalVariable("source", r.Gauge) { Parameter = new Parameter("source", r.Gauge) }, 18),
            "field" => new FieldReferenceExpression(Node(18), r.V),
            _ => CloneFragments.Call(new Method("Make", r.Gauge, [], new MemberModifiers { IsStatic = true }), null, 18),
        };

        var found = Assert.Single(OwnershipReports.CloneReturns(clone, [returned], r.View()));

        Assert.Equal(["Clone", "Gauge", reason], Args(found));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [Trait("Tier", "1")]
    public void AMemberMappedToTheIClonableSlotIsJudgedWhateverItsName(bool mapped)
    {
        var r = new ReportFragments();
        var clones = new CloneFragments();
        var cache = CloneFragments.Class("Cache");
        var copy = CloneFragments.Method(cache, "Copy", cache, null);
        cache.ConformancesList.Add(new ConformanceDeclaration(cache, clones.ClonableOf(cache), "Probe", mapped ? [new MethodMapping(copy, clones.Slot, clones.Clonable)] : [], [], Node()));
        var returned = Ref(r.Local("shared", type: cache), 18);

        string[] expected = mapped ? ["MIST0543"] : [];

        Assert.Equal(expected, OwnershipReports.CloneReturns(copy, [returned], r.View()).Select(found => found.Descriptor.Number.Value));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void OnlyTheUnfreshReturnOfAMixedCloneBodyIsReported()
    {
        var s = new SignatureFragments();
        var type = s.Typed(OwnedSlotFragments.Class("Cache", default));
        var stored = OwnedSlotFragments.Hold(type, "Shared", type);
        var chooseFresh = OwnedSlotFragments.Hold(type, "ChooseFresh", s.U.F.Model.Type("Boolean"));
        var condition = new FieldReferenceExpression(Node(20), chooseFresh);
        var unfresh = new FieldReferenceExpression(Node(40), stored);
        var fresh = new NewExpression(Node(30), type, [], null, [], []);
        var choose = new IfStatement(condition, Block(new ReturnStatement(fresh, type)), Block(new ReturnStatement(unfresh, type)));
        var method = s.Method(type, "Clone", type, Block(choose));

        var checkedBody = BodyCheck.Check(new FlowGraphs(), SignaturePass.BodyOf(method, null, MemberSignature.Nothing), Signatures.Empty, s.Clones());
        var finding = Assert.Single(OwnershipReports.CloneReturns(method, checkedBody.UnfreshReturns, checkedBody.View));

        Assert.False(checkedBody.Proved.ReturnsFresh);
        Assert.Equal("MIST0543", finding.Descriptor.Number.Value);
        Assert.Same(unfresh.Node, finding.At);
        Assert.Same(unfresh, Assert.Single(finding.About));
    }
}