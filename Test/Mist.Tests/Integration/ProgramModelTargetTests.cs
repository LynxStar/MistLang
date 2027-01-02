using System.Reflection;
using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Emitter.Cleanup;
using Mist.Backends.CSharpTranspiler.Emitter.Facts;
using Mist.Backends.CSharpTranspiler.Emitter.Printing;
using Mist.Backends.CSharpTranspiler.Emitter.Requests;
using Mist.Backends.CSharpTranspiler.Emitter.Safety;
using Mist.Backends.CSharpTranspiler.Emitter.Storage;
using Mist.Backends.CSharpTranspiler.Emitter.Tree;
using Mist.Backends.CSharpTranspiler.Emitter.Waits;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Integration;

[Trait("Tier", "4")]
public sealed class ProgramModelTargetTests : ProgramModelProbe
{
    public ProgramModelTargetTests() : base("mist-program-model-target-")
    {
    }

    protected override string Fixtures => "";

    protected override string Preamble => "";

    [Fact]
    public void AnInheritedMemberReachesTheBackendThroughTheSelectedTargetsResult()
    {
        var model = Build("""
            namespace Probe;
            public class Root { public int Kept; }
            public class Leaf : Root { public int Read(Leaf other) { return other.Kept; } }
            """, out var binding);
        Assert.Empty(binding);
        var bag = new DiagnosticBag();
        var refinements = new SlotRefinements();
        var graphs = ProgramAnalysisRunner.Run(model, bag, refinements: refinements);
        Assert.False(bag.HasErrors);

        var root = Assert.IsType<ClassType>(model.FindType("Probe", "Root"));
        var access = Assert.Single(SourceBodies.Of(model).SelectMany(body => BodyWalker.DescendantsAndSelf(body.Root)).OfType<MemberAccessExpression>());
        var found = Assert.IsType<FieldResult>(access.Member);
        Assert.Same(Assert.Single(root.FieldsList), found.Field);
        Assert.Same(root, found.DeclaringType);
        Assert.All(
            [found.GetType(), typeof(TypeNamingRegistry), typeof(NearestCandidates), typeof(ResolutionFrame), typeof(DeclaringChain), typeof(SpreadProjectionName)],
            type => Assert.Equal(Target(), type.Assembly.GetName().Name));

        var facts = new ProgramFacts(model, graphs, refinements);
        var closed = ProgramClosure.Build(model.SelfAssembly!, new AnalysisHandoff(model, facts), null, model.Assemblies);
        var safe = WaitSafety.Check(Representation.Choose(WaitAnalysis.Run(closed, facts.Waits(closed)), facts.ReadonlyReceivers()));
        var paths = model.SelfAssembly!.CompilationUnits.SelectMany(unit => unit.Types.Select(type => (type, unit.SourcePath)))
            .ToDictionary(pair => pair.type, pair => pair.SourcePath);
        var printed = SourcePrinter.Print(TreeCleanup.Run(TreeBuilder.Build(safe, paths)));

        Assert.Contains(printed.Files, file => file.Content.Contains("return other.Kept;", StringComparison.Ordinal));
    }

    [Fact]
    public void AFailedNameKeepsItsAnchorAndAResolvedOneIsJudgedAtItsOwn()
    {
        var model = Build("""
            namespace Probe;
            public class Root { private class Hidden { } }
            public class Leaf
            {
                private Missing lost;
                private Root.Hidden seen;
            }
            """, out var binding);
        var unresolved = Assert.Single(binding);
        Assert.Equal(("MIST0298", 5, 13), At(unresolved));

        var bag = new DiagnosticBag();
        _ = ProgramAnalysisRunner.Run(model, bag);

        var refused = Assert.Single(bag.ToImmutableArray(), finding => finding.Severity == DiagnosticSeverity.Error);
        var naming = Assert.Single(model.TypeNamings.Namings, naming => naming.Named.Name == "Hidden");
        Assert.Equal("MIST0160", refused.Number.Value);
        Assert.Equal(DiagnosticHelper.ResolveLocation(naming.Node).Location, refused.Location);
        Assert.DoesNotContain(model.TypeNamings.Namings, naming => naming.Named.Name == "Missing");
    }

    private static string? Target()
    {
        return typeof(ProgramModelTargetTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;
    }

    private static (string Number, int Line, int Column) At(Diagnostic finding)
    {
        var start = finding.Position().Start;
        return (finding.Number.Value, start.Line, start.Column);
    }
}