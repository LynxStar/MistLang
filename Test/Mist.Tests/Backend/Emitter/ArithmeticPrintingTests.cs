using Mist.Backends.CSharpTranspiler.Emitter.Printing;
using Mist.Backends.CSharpTranspiler.Emitter.Storage;

namespace Mist.Tests.Backend.Emitter;

[Trait("Tier", "1")]
public sealed class ArithmeticPrintingTests
{
    [Fact]
    public void OnlyConstantWrappingArithmeticNeedsUnchecked()
    {
        var type = new CsNamed("System", "Int32");
        var one = new CsLiteral(1, type);
        var variable = new CsVariable(new CsLocal("value", type, false));
        var sum = new CsBinary(CsBinaryKind.Add, new CsLiteral(int.MaxValue, type), new CsCast(type, one), Wrap: true);

        Assert.True(SourcePrinter.NeedsUnchecked(sum));
        Assert.False(SourcePrinter.NeedsUnchecked(sum with { Wrap = false }));
        Assert.False(SourcePrinter.NeedsUnchecked(sum with { Right = new CsCast(type, variable) }));
        Assert.False(SourcePrinter.NeedsUnchecked(sum with { Left = variable }));
    }
}