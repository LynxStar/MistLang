using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.Backends.CSharpTranspiler.Staged.Declarations;
using Mist.Backends.CSharpTranspiler.Staged.Requests;
using Mist.Backends.CSharpTranspiler.Staged.Steps;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend.Staged.Declarations;

public sealed class StagedCensusTests
{
    [Fact]
    [Trait("Tier", "1")]
    public void RefusedBodyDoesNotStopTheClosedBodyQueue()
    {
        var project = HandBuiltModel.Class("Project");
        project.Assembly = new MistAssembly("Project", MistAssemblyKind.Self);
        var library = HandBuiltModel.Class("Library");
        library.Assembly = new MistAssembly("Standard", MistAssemblyKind.Standard);
        var refused = new Method("Refused", project, [], default)
        {
            DeclaringType = project,
            Body = HandBuiltModel.Block(new BreakStatement()),
        };
        var kept = new Method("Kept", project, [], default) { DeclaringType = project, Body = HandBuiltModel.Block() };
        var reached = new Method("Reached", library, [], default) { DeclaringType = library, Body = HandBuiltModel.Block() };
        project.MethodsList.AddRange([refused, kept]);
        library.MethodsList.Add(reached);
        var census = new StagedCensus();
        var closure = new CloseDeclarations(signature =>
        {
            if(signature.Key.Declaration == refused)
            {
                throw new UnsupportedConstructException("statement: refused test construct");
            }

            var calls = signature.Key.Declaration == kept ? new[] { MethodKey.Plain(reached) } : [];
            return new LoweredBody(signature, [], null, new LoweredBlock(signature), new BodyReferences([], [.. calls], [], false));
        }, census);

        var closed = closure.From(refused, [project]);

        Assert.Equal([kept, reached], closed.Declarations.SelectMany(type => type.Members).Select(member => member.Signature.Key.Declaration));
        var row = Assert.Single(census.Rows, row => row is { Kind: "body", Outcome: "refused" });
        Assert.Equal("Refused()", row.Member);
        Assert.Equal(1, row.Statements);
        Assert.Equal(["statement: refused test construct"], row.Details);
        Assert.Equal(2, census.Rows.Count(row => row is { Kind: "body", Outcome: "lowered" }));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void ABodyTheCheckRejectsIsRecordedWithItsFindings()
    {
        var project = HandBuiltModel.Class("Project");
        project.Assembly = new MistAssembly("Project", MistAssemblyKind.Self);
        var rejected = new Method("Rejected", project, [], default) { DeclaringType = project, Body = HandBuiltModel.Block() };
        project.MethodsList.Add(rejected);
        var census = new StagedCensus();
        var finding = new BodyFinding(BodyRule.ReleasedExactlyOnce, "a is never released");
        var closure = new CloseDeclarations(_ => throw new BodyCheckException("Project.Rejected()", [finding]), census);

        var closed = closure.From(rejected, [project]);

        Assert.Empty(closed.Declarations.SelectMany(type => type.Members));
        var row = Assert.Single(census.Rows, row => row.Kind == "body");
        Assert.Equal("rejected", row.Outcome);
        Assert.Equal(["rule 3 (released exactly once): a is never released"], row.Details);
        Assert.DoesNotContain(census.Rows, row => row.Kind == "crash");
    }

    [Fact]
    [Trait("Tier", "2")]
    public void InspectionFindsBothOperandsAndTheFollowingStatement()
    {
        var f = new LifetimeFragments();
        var node = HandBuiltModel.Node();
        var left = new DefaultExpression(node, f.Int32);
        var right = new CloneExpression(node, HandBuiltModel.Literal(f.Int32, 9));
        var sum = new BinaryExpression(node, left, BinaryOperatorKind.Add, right, f.Int32);
        var block = HandBuiltModel.Block(LifetimeFragments.Run(sum), new UnsupportedStatement(node));
        var method = f.Function("Check", block);
        var request = new BodyRequest(method, block, TypeSubstitution.Empty, LifetimePlan.Empty,
            new([]), f.Boolean, f.Int32, new());
        var refusals = new BodyRefusals();

        var first = Assert.Throws<UnsupportedConstructException>(() => BodyLowering.Lower(request));
        BodyLowering.Inspect(request, refusals);

        Assert.Equal("expression: DefaultExpression", first.Message);
        Assert.Equal(["expression: CloneExpression", "expression: DefaultExpression", "statement: UnsupportedStatement"],
            refusals.Reasons.Order(StringComparer.Ordinal));
    }
}