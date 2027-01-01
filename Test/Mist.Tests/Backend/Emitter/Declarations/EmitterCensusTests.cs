using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Backends.CSharpTranspiler.Emitter.Declarations;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend.Emitter.Declarations;

public sealed class EmitterCensusTests
{
    [Fact]
    [Trait("Tier", "2")]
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
        var census = new EmitterCensus();
        var closure = new CloseDeclarations(signature =>
        {
            if(signature.Key.Declaration == refused)
            {
                throw new UnsupportedConstructException("statement: refused test construct");
            }

            var references = new BodyReferences([], signature.Key.Declaration == kept ? [(MethodKey.Plain(reached), null)] : [], []);
            return new LoweredBody(signature, [], null, new LoweredBlock(signature), references);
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
    [Trait("Tier", "2")]
    public void ABodyTheCheckRejectsIsRecordedWithItsFindings()
    {
        var project = HandBuiltModel.Class("Project");
        project.Assembly = new MistAssembly("Project", MistAssemblyKind.Self);
        var rejected = new Method("Rejected", project, [], default) { DeclaringType = project, Body = HandBuiltModel.Block() };
        project.MethodsList.Add(rejected);
        var census = new EmitterCensus();
        var finding = new BodyFinding(BodyRule.ReleasedExactlyOnce, "a is never released");
        var closure = new CloseDeclarations(_ => throw new BodyCheckException("Project.Rejected()", [finding]), census);

        var closed = closure.From(rejected, [project]);

        Assert.Empty(closed.Declarations.SelectMany(type => type.Members));
        var row = Assert.Single(census.Rows, row => row.Kind == "body");
        Assert.Equal("rejected", row.Outcome);
        Assert.Equal(["rule 3 (released exactly once): a is never released"], row.Details);
        Assert.DoesNotContain(census.Rows, row => row.Kind == "crash");
    }
}