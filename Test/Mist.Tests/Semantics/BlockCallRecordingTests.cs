using Mist.Common.Diagnostics;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "3")]
public sealed class BlockCallRecordingTests : ProgramModelProbe
{
    public BlockCallRecordingTests()
        : base("MistBlockCall_")
    {
    }

    protected override string Fixtures { get; } = """
        public class Rows<R> { }
        <U> extension(Rows<U> self) { public string Read(U value) { return "read"; } public int Size { get { return 1; } } }
        """;

    protected override string Preamble { get; } = "var rows = new Rows<int>();";

    [Theory]
    [InlineData("var read = rows.Read(3);")]
    [InlineData("func<int, string> read = rows.Read;")]
    public void ACallOfABlocksMethodWithoutTypeParameters_IsRecordedWithWhatItsReceiverClosedTheBlockWith(string statement)
    {
        var model = BuildModel(statement, "", "", out var diagnostics);

        Assert.Empty(diagnostics.Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));
        var called = model.GenericCalls.OfBlocks().Where(method => method.Name == "Read").Distinct().ToList();
        var parameter = Assert.Single(Assert.Single(called).ClosedBlock!.TypeParametersList);
        Assert.Equal("Int32", called[0].BlockClosing.Apply(parameter, interner: null).Name);
        Assert.DoesNotContain(model.GenericCalls.All(), call => call.Method.Name == "Read");
    }

    [Fact]
    public void AReadOfABlocksProperty_IsRecordedWithWhatItsReceiverClosedTheBlockWith()
    {
        var model = BuildModel("var size = rows.Size;", "", "", out var diagnostics);

        Assert.Empty(diagnostics.Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));
        var read = Assert.Single(model.GenericCalls.Reads());
        Assert.Equal("Size", read.Property.Name);
        Assert.Equal("Int32", read.BlockClosing!.Apply(Assert.Single(read.Block!.TypeParametersList), interner: null).Name);
    }
}