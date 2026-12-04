using Mist.ProgramAnalysis.Ownership;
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

        var checkedBody = BodyCheck.Check(SignaturePass.BodyOf(method, null, MemberSignature.Nothing), Signatures.Empty, s.Clones());
        var finding = Assert.Single(OwnershipReports.CloneReturns(method, checkedBody.UnfreshReturns, checkedBody.View));

        Assert.False(checkedBody.Proved.ReturnsFresh);
        Assert.Equal("MIST0543", finding.Descriptor.Number.Value);
        Assert.Same(unfresh.Node, finding.At);
        Assert.Same(unfresh, Assert.Single(finding.About));
    }
}