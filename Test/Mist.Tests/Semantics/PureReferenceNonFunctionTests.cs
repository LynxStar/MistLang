using Mist.Common.Diagnostics;
using Mist.Common.Source;
using Mist.Generated;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using SourceSpan = Storm.Runtime.SourceSpan;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class PureReferenceNonFunctionTests
{
    [Fact]
    public void ResolvedNonFunctionReportsItsTypeAndMarksResolutionFailed()
    {
        var built = new HandBuiltModel();
        var diagnostics = new DiagnosticBag();
        var context = new BuilderContext(built.Model, diagnostics, NullAmbientTypeProvider.Instance);
        var widget = HandBuiltModel.Class("Widget");
        var source = new SourceText("pure-reference.mist", "    pure Widget value;");
        var node = new NamedSingleTypeRefSingleTypeRefNode
        {
            Origin = new ParsedOrigin(source),
            Span = new SourceSpan(4, 11),
        };
        var failures = 0;

        var applied = PureFunctionReference.Apply(widget, node, context, () => failures++);

        var finding = Assert.Single(diagnostics.Admitted);
        Assert.Equal("MIST0322", finding.Number.Value);
        Assert.Equal(DiagnosticSeverity.Error, finding.Severity);
        Assert.Equal(new TypeValue("<synthetic>:Probe.Widget", "Widget"), Assert.Single(finding.Arguments));
        Assert.Equal(new SourceRange(new SourceIdentity(source), 4, 11), finding.Location);
        Assert.Equal(1, failures);
        Assert.Same(widget, applied);
    }

    [Fact]
    public void ResolvedFunctionKeepsItsSignatureAndDoesNotMarkResolutionFailed()
    {
        var built = new HandBuiltModel();
        var diagnostics = new DiagnosticBag();
        var context = new BuilderContext(built.Model, diagnostics, NullAmbientTypeProvider.Instance);
        var first = HandBuiltModel.Class("First");
        var second = HandBuiltModel.Class("Second");
        var result = HandBuiltModel.Class("Result");
        var function = new FunctionType([first, second], result);
        var failures = 0;

        var applied = PureFunctionReference.Apply(function, HandBuiltModel.Node(16), context, () => failures++);

        var pure = Assert.IsAssignableFrom<IFunctionType>(applied);
        Assert.True(pure.IsPure);
        Assert.Collection(pure.ParameterTypes, parameter => Assert.Same(first, parameter), parameter => Assert.Same(second, parameter));
        Assert.Same(result, pure.ReturnType);
        Assert.Empty(diagnostics.Admitted);
        Assert.Equal(0, failures);
    }
}