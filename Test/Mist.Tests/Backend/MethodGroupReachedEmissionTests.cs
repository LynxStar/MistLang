using System.Collections.Immutable;
using Mist.Backends.Contracts;
using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.Driver.Contracts;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

using CompilationUnit = Mist.ProgramModel.Model.CompilationUnit;

namespace Mist.Tests.Backend;

/// <summary>
/// Hand-built because no source reaches this arm: the postfix binder converts every group a function type
/// consumes and refuses the rest (MIST0387 for <c>var f = text.Pick;</c>), so these models are what a frontend gap
/// would hand the emitter. The receiver and the group sit at different offsets, so a refusal reported at the
/// receiver lands at the wrong offset.
/// </summary>
public sealed class MethodGroupReachedEmissionTests : IDisposable
{
    private const int ReceiverOffset = 20;
    private const int GroupOffset = 31;

    private const string Refusal =
        "Internal compiler error: the method group 'Pick' reached emission without having been resolved to a single "
        + "overload. This is a bug in the compiler, not an error in your source.";

    private readonly string outputDir = Path.Combine(Path.GetTempPath(), "mist-method-group-emission-" + Guid.NewGuid().ToString("N"));
    private readonly HandBuiltModel built = new();
    private readonly DiagnosticBag diagnostics = new(PipelineStage.Backend);

    public void Dispose()
    {
        if(Directory.Exists(outputDir))
        {
            Directory.Delete(outputDir, recursive: true);
        }
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AnUnresolvedGroupAtTheEmitter_IsAnErrorAtTheGroupNamingTheMember()
    {
        BodyEmitter.ResetTemporaries();
        BodyEmitter.EmitExpression(Group(), new CSharpWriter(), diagnostics);

        var refusal = Assert.Single(diagnostics.ToImmutableArray());
        Assert.Equal("MIST0017", refusal.Number.Value);
        Assert.Equal(DiagnosticSeverity.Error, refusal.Severity);
        var at = Assert.IsType<SourceRange>(refusal.Location);
        Assert.Equal(("Program.mist", GroupOffset), (at.Path, at.Offset));
        Assert.Equal("Pick", Assert.IsType<NameValue>(Assert.Single(refusal.Arguments)).Name);
        Assert.Equal(Refusal, refusal.Message);
    }

    [Fact]
    [Trait("Tier", "3")]
    public void AnUnresolvedGroupInAMethodBody_LeavesTranspilationNothingToHandToRoslyn()
    {
        var self = built.Model.AddSelfAssembly("Probe", isLibrary: true);
        var unit = new CompilationUnit { SourcePath = "Program.mist", RelativePath = "" };
        self.CompilationUnits.Add(unit);
        var holder = new ClassType("Holder", "Probe", new Scope(null), null, null)
        {
            Assembly = self,
            Modifiers = new MemberModifiers { Accessibility = Accessibility.Public },
        };
        holder.MethodsList.Add(new Method("Check", UnknownType.Instance, [new Parameter("text", built.Type("String"))],
            new MemberModifiers { Accessibility = Accessibility.Public })
        {
            DeclaringType = holder,
            Body = HandBuiltModel.Block(new ExpressionStatement(Group())),
        });
        _ = built.Model.RegisterType(holder);
        unit.Types.Add(holder);

        Assert.Null(Transpile());

        var refusal = Assert.Single(diagnostics.ToImmutableArray());
        Assert.Equal(("MIST0017", DiagnosticSeverity.Error), (refusal.Number.Value, refusal.Severity));
        Assert.Equal(Refusal, refusal.Message);
    }

    private MethodGroupExpression Group()
    {
        var text = built.Type("String");
        var receiver = new LocalReferenceExpression(HandBuiltModel.Node(ReceiverOffset, "Program.mist"), new LocalVariable("text", text));
        Method[] overloads =
        [
            new Method("Pick", text, [new Parameter("index", built.Type("Int32"))], new MemberModifiers { Accessibility = Accessibility.Public }),
            new Method("Pick", text, [new Parameter("key", text)], new MemberModifiers { Accessibility = Accessibility.Public }),
        ];

        return new MethodGroupExpression(HandBuiltModel.Node(GroupOffset, "Program.mist"), receiver, "Pick", overloads, null);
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