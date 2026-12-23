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
        public class Box<B> { }
        public class Crate<C> : Box<C> { }
        <T> extension(Box<T> self) { public string Pick(int value) { return "box"; } }
        <T> extension(Crate<T> self) { public string Pick(string value) { return "crate"; } }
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
    public void ACallOfALessSpecificBlockKeptFromAnAttempt_IsStillRecorded()
    {
        var model = BuildModel("var picked = new Crate<int>().Pick(3);", "", "", out var diagnostics);

        Assert.Empty(diagnostics.Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));
        Assert.Contains(model.GenericCalls.OfBlocks(), method => method.Name == "Pick");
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

    [Fact]
    public void AReadOfABlocksPropertyKeptFromAnAttempt_IsStillRecorded()
    {
        var model = BuildModel("var picked = new Crate<int>().Pick(rows.Size);", "", "", out var diagnostics);

        Assert.Empty(diagnostics.Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));
        Assert.Contains(model.GenericCalls.Reads(), read => read.Property.Name == "Size");
    }
}