using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// ownership-v3 Requirement 10.1 over hand-built bodies: a pattern variable is a lease, so storing it back into the owned
/// holder it leases is the owned destination's one refusal, while a fresh value stored there under the lease stays the
/// lease's own refusal.
/// </summary>
[Trait("Tier", "2")]
public sealed class PatternLeaseStoreTests
{
    private readonly OwnedSlotFragments f = new();
    private readonly ClassType node = Class("Node", new MemberModifiers { Discipline = SubstructuralDiscipline.Linear });

    [Theory]
    [InlineData("its own lease", "MIST0508 MIST0229 MIST0264")]
    [InlineData("a fresh value", "MIST0229")]
    public void AStoreIntoAHolderWhileItsPatternLeaseIsLiveIsRefusedOnce(string stored, string expected)
    {
        var optional = new UnionType([node, f.Void]);
        var u = Local("u", optional, infers: true);
        var x = Local("x", node, infers: true);
        Expression value = stored == "its own lease" ? Ref(x) : New(node);
        var test = new IsPatternExpression(HandBuiltModel.Node(), Ref(u), new TypeTestPattern(HandBuiltModel.Node(), node, x, node), f.Model.Type("Boolean"));
        var member = f.Body(f.Rig, "M", ThisTier.Borrowed, Declare(u, New(node)), new IfStatement(test, HandBuiltModel.Block(Run(Assign(Ref(u), value))), null));
        using var entered = Entered();

        Assert.Equal(expected.Split(' '), Everything(member).Select(diagnostic => diagnostic.Number.Value));
    }

    private IDisposable Entered()
    {
        var unit = new CompilationUnit { SourcePath = "hand-built.mist" };
        unit.Types.AddRange([.. f.Types.OfType<DeclaredType>(), node]);
        f.Model.Model.AddSelfAssembly("Probe", isLibrary: true).CompilationUnits.Add(unit);
        return FlowGraphs.Enter(f.Model.Model);
    }

    private IReadOnlyList<Diagnostic> Everything(Method member)
    {
        IProgramAnalyzer[] analyzers = [new OwnershipAnalyzer(), new TierAnalyzer(), new HandOutAnalyzer(), new TierInferenceAnalyzer()];
        return [.. analyzers.SelectMany(analyzer => f.Model.Analyze(analyzer, member.Body!, [.. f.Types, node], f.Rig, member))];
    }
}