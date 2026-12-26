using Mist.Lowering;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;

namespace Mist.Tests.Lowering;

[Trait("Tier", "1")]
public sealed class ClosedProgramTests
{
    [Fact]
    public void BodyRequestsIdentifyMissingBodiesBeforeAskingForAPlan()
    {
        var input = new AnalysisHandoff(new(), new());
        var member = new Method("Missing", HandBuiltModel.Class("Owner"), [], default);

        var error = Assert.Throws<UnsupportedConstructException>(() => input.Request(member, TypeSubstitution.Empty));
        Assert.Contains("bodyless member Missing", error.Message);
    }

    [Fact]
    public void RootsIncludeUncalledProjectMembersAndOnlyReachedStandardMethods()
    {
        var project = HandBuiltModel.Class("Project");
        project.Assembly = new MistAssembly("Project", MistAssemblyKind.Self);
        var library = HandBuiltModel.Class("Library");
        library.Assembly = new MistAssembly("Standard", MistAssemblyKind.Standard);
        var main = new Method("Main", project, [], default) { DeclaringType = project };
        var unused = new Method("Unused", project, [], default) { DeclaringType = project };
        project.MethodsList.AddRange([main, unused]);
        var reached = new Method("Reached", library, [], default) { DeclaringType = library };
        var skipped = new Method("Skipped", library, [], default) { DeclaringType = library };
        library.MethodsList.AddRange([reached, skipped]);
        var visits = new List<Method>();
        var closure = new CloseDeclarations(method =>
        {
            visits.Add(method);
            var references = new BodyReferences([], method == main ? [main, reached] : [], [], false);
            return new LoweredBody(method, [], null, new LoweredBlock(method), references);
        });

        var program = closure.From(main, [project]);

        Assert.Equal([main, unused, reached], visits);
        Assert.Same(reached, Assert.Single(program.Declarations.Single(type => type.Declaration == library).Members).Declaration);
    }

    [Fact]
    public void WaitingPropagatesThroughARecursiveComponentButNotToItsOtherCallees()
    {
        var owner = HandBuiltModel.Class("Owner");
        var a = new Method("A", owner, [], default);
        var b = new Method("B", owner, [], default);
        var waits = new Method("Wait", owner, [], default);
        var leaf = new Method("Leaf", owner, [], default);

        var result = WaitAnalysis.Propagate([
            (a, new BodyReferences([], [b, leaf], [], false)),
            (b, new BodyReferences([], [a, waits], [], false)),
            (waits, new BodyReferences([], [], [], true)),
            (leaf, new BodyReferences([], [], [], false))]);

        Assert.True(result.SetEquals([a, b, waits]));
    }
}