using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.Common.Source;
using Mist.Generated;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

/// <summary>
/// MIST0009 refuses a method declared both <c>readonly</c> and <c>ref</c>, once, at the type that owns
/// the declaration. Hand-built because the refusal is the emitter's own decision: compiling a program
/// to watch it would run every stage for a single-stage invariant.
/// </summary>
[Trait("Tier", "2")]
public sealed class ReadonlyRefReturnRefusalTests
{
    private readonly HandBuiltModel built = new();

    [Fact]
    public void AStructOwningAReadonlyRefMethodIsRefusedOnceAtItsOwnDeclaration()
    {
        var cell = new StructType("Cell", "Probe", new Scope(null), null, Declaration("cell.mist", 7, 4));
        _ = Declare(cell, "Both", isRef: true, isReadonly: true);

        var (_, diagnostics) = Emit(cell);

        var refusal = Assert.Single(diagnostics);
        Assert.Equal(("MIST0009", DiagnosticSeverity.Error), (refusal.Number.Value, refusal.Severity));
        var at = Assert.IsType<SourceRange>(refusal.Location);
        Assert.Equal(("cell.mist", 7, 4), (at.Path, at.Offset, at.Length));
        Assert.Contains("Method 'Both'", refusal.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void EitherModifierAloneIsNotRefused(bool isRef, bool isReadonly)
    {
        var cell = new StructType("Cell", "Probe", new Scope(null), null, Declaration("cell.mist", 7, 4));
        _ = Declare(cell, "Single", isRef, isReadonly);

        var (text, diagnostics) = Emit(cell);

        Assert.Contains(" Single()", text, StringComparison.Ordinal);
        Assert.Empty(diagnostics);
    }

    [Fact]
    public void AnAbstractOwnsItsSlotAndItsDefault_EachRefusedOnceAtTheAbstract()
    {
        var viewer = new AbstractType("Viewer", "Probe", new Scope(null), null, Declaration("viewer.mist", 3, 6));
        _ = Declare(viewer, "Slot", isRef: true, isReadonly: true);
        _ = Declare(viewer, "Shared", isRef: true, isReadonly: true, withBody: true);

        var (_, diagnostics) = Emit(viewer);

        Assert.Equal(2, diagnostics.Count);
        Assert.All(diagnostics, refusal =>
        {
            Assert.Equal("MIST0009", refusal.Number.Value);
            var at = Assert.IsType<SourceRange>(refusal.Location);
            Assert.Equal(("viewer.mist", 3, 6), (at.Path, at.Offset, at.Length));
        });
        Assert.Contains("Method 'Slot'", diagnostics[0].Message, StringComparison.Ordinal);
        Assert.Contains("Method 'Shared'", diagnostics[1].Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AConformerRestatingTheAbstractsDefaultDoesNotReportItAgain()
    {
        var viewer = new AbstractType("Viewer", "Probe", new Scope(null), null, Declaration("viewer.mist", 3, 6));
        _ = Declare(viewer, "Shared", isRef: true, isReadonly: true, withBody: true);
        var reader = new ClassType("Reader", "Probe", new Scope(null), null, Declaration("reader.mist", 40, 6));
        reader.BaseAbstractTypes.Add(viewer);

        var (text, diagnostics) = Emit(reader);

        Assert.Contains(" Shared()", text, StringComparison.Ordinal);
        Assert.Empty(diagnostics);
    }

    private static BodyTypeTypeDeclarationNode Declaration(string path, int offset, int length)
    {
        return new BodyTypeTypeDeclarationNode
        {
            Span = new Storm.Runtime.SourceSpan(offset, length),
            Origin = new ParsedOrigin(new SourceText(path, new string(' ', offset + length))),
        };
    }

    private Method Declare(MemberType owner, string name, bool isRef, bool isReadonly, bool withBody = false)
    {
        var modifiers = DeclarationFragments.Public with { IsRef = isRef, IsReadonly = isReadonly };
        var method = new Method(name, built.Type("Int32"), [], modifiers)
        {
            DeclarationNode = HandBuiltModel.Node(1, "member.mist"),
            DeclaringType = owner,
            Body = withBody ? HandBuiltModel.Block() : null,
        };
        owner.MethodsList.Add(method);
        return method;
    }

    private static (string Text, IReadOnlyList<Diagnostic> Diagnostics) Emit(MemberType type)
    {
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag(PipelineStage.Backend);

        TypeEmitter.EmitTypeBody(type, new ConstraintClosureMap(), new VariadicUseRegistry(), writer, diagnostics);

        return (writer.ToString(), diagnostics.ToImmutableArray());
    }
}