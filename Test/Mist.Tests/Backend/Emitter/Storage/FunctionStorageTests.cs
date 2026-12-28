using System.Collections.Immutable;
using Mist.Backends.CSharpTranspiler.Emitter.Storage;
using Mist.Common.Diagnostics;

namespace Mist.Tests.Backend.Emitter.Storage;

[Trait("Tier", "1")]
public sealed class FunctionStorageTests
{
    [Theory]
    [InlineData(false, false, "Action", 16)]
    [InlineData(false, true, "Func", 17)]
    [InlineData(true, false, "Func", 17)]
    public void OnlyInputsCountTowardTheBuiltInDelegateCeiling(bool waits, bool returnsValue, string name, int arguments)
    {
        var integer = new CsNamed("System", "Int32");
        CsType result = returnsValue ? integer : new CsVoid();
        var inputs = Enumerable.Repeat<CsType>(integer, 16).ToImmutableArray();

        var fit = Assert.IsType<CsConstructed>(FunctionStorage.Choose(inputs, result, waits).Type);
        Assert.Equal(new CsNamed("System", name), fit.Definition);
        Assert.Equal(arguments, fit.Arguments.Length);

        var diagnostics = new DiagnosticBag(PipelineStage.Backend);
        var refused = Assert.Throws<StorageDiagnosticException>(() => FunctionStorage.Choose(inputs.Add(integer), result, waits));
        refused.Report(diagnostics);
        var finding = Assert.Single(diagnostics.Admitted);
        Assert.Equal(BackendDiagnostics.DelegateCeilingExceeded.Number, finding.Number);
        Assert.Equal(new QuantityValue(17), finding.Arguments[1]);
        Assert.Equal(new QuantityValue(16), finding.Arguments[2]);
    }
}