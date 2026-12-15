using System.Collections.Immutable;
using Mist.Backends.Contracts;
using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.Driver.Contracts;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

using CompilationUnit = Mist.ProgramModel.Model.CompilationUnit;

namespace Mist.Tests.Backend;

/// <summary>
/// The model is the one <c>type Origin = unknown (0, 0);</c> and <c>u is Origin</c> bind to: the tuple predicate over
/// <c>unknown</c> binds to null without a diagnostic (MIST-2289), so if the declaration ever reports its own error the
/// refusal stops being reachable from source and only these hand-built models reach it.
/// </summary>
public sealed class UnboundRefinementPredicateRefusalTests : IDisposable
{
    private const string Refusal =
        "The refinement 'Origin' cannot be tested here: its predicate over 'unknown' did not bind, "
        + "and testing the base type alone would succeed for every value.";

    private readonly string outputDir = Path.Combine(Path.GetTempPath(), "mist-unbound-refinement-" + Guid.NewGuid().ToString("N"));
    private readonly HandBuiltModel built = new();
    private readonly DiagnosticBag diagnostics = new();

    public void Dispose()
    {
        if(Directory.Exists(outputDir))
        {
            Directory.Delete(outputDir, recursive: true);
        }
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ATestOfARefinementWhosePredicateDidNotBind_IsRefusedAtTheTestedType()
    {
        BodyEmitter.ResetTemporaries();
        BodyEmitter.EmitExpression(UnboundTest(offset: 31), new CSharpWriter(), diagnostics);

        var refusal = Assert.Single(diagnostics.ToImmutableArray());
        Assert.Equal("MIST0022", refusal.Number.Value);
        Assert.Equal(DiagnosticSeverity.Error, refusal.Severity);
        var at = Assert.IsType<SourceRange>(refusal.Location);
        Assert.Equal(("Program.mist", 31), (at.Path, at.Offset));
        Assert.Equal(Refusal, refusal.Message);
    }

    [Fact]
    [Trait("Tier", "3")]
    public void ARefusalInAMethodBody_LeavesTranspilationNothingToHandToRoslyn()
    {
        var self = built.Model.AddSelfAssembly("Probe", isLibrary: true);
        var unit = new CompilationUnit { SourcePath = "Program.mist", RelativePath = "" };
        self.CompilationUnits.Add(unit);
        var holder = new ClassType("Holder", "Probe", new Scope(null), null, null)
        {
            Assembly = self,
            Modifiers = new MemberModifiers { Accessibility = Accessibility.Public },
        };
        holder.MethodsList.Add(new Method("Check", UnknownType.Instance, [], new MemberModifiers { Accessibility = Accessibility.Public })
        {
            DeclaringType = holder,
            Body = HandBuiltModel.Block(new ExpressionStatement(UnboundTest(offset: 31))),
        });
        _ = built.Model.RegisterType(holder);
        unit.Types.Add(holder);

        Assert.Null(Transpile());

        var refusal = Assert.Single(diagnostics.ToImmutableArray());
        Assert.Equal(DiagnosticSeverity.Error, refusal.Severity);
        Assert.Equal(Refusal, refusal.Message);
    }

    private IsPatternExpression UnboundTest(int offset)
    {
        var origin = new RefinedType(UnknownType.Instance, HandBuiltModel.Node(), "Origin");
        var value = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("u", UnknownType.Instance));
        var tested = new TypeTestPattern(HandBuiltModel.Node(offset, "Program.mist"), origin, binding: null, refinement: null);
        return new IsPatternExpression(HandBuiltModel.Node(), value, tested, built.Type("Boolean"));
    }

    private Startup? Transpile()
    {
        var options = new CompilerOptions(
            ProjectFolder: outputDir,
            SourcePaths: ImmutableArray.Create("Program.mist"),
            Backend: new BackendId("csharp"),
            OutputDirectory: outputDir,
            BinDirectory: Path.Combine(outputDir, "bin"),
            ProjectName: "Probe",
            NamespaceRoot: "Probe",
            OutputType: ProjectOutputType.Library);

        return new CSharpEmitterV2(built.Model, options, [], diagnostics, _ => null).Transpile();
    }
}