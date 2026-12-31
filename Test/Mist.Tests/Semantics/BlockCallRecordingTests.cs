using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class BlockCallRecordingTests
{
    private readonly ExtensionFragments extensions = new();

    public BlockCallRecordingTests()
    {
        var rows = HandBuiltModel.Class("Rows<>");
        _ = DeclarationFragments.Parameter(rows, rows.Scope, "R");
        var block = extensions.Open("U", rows, "RowsExtensions");
        _ = extensions.Method(block, "Read", Assert.Single(block.TypeParametersList));
        block.PropertiesList.Add(new Property("Size", extensions.Int, DeclarationFragments.Public) { DeclaringBlock = block });
        _ = extensions.Method(extensions.Open("T", extensions.Box, "BoxExtensions"), "Pick", extensions.Int);
        _ = extensions.Method(extensions.Open("T", extensions.Crate, "CrateExtensions"), "Pick", extensions.Text);
        _ = extensions.Binding.Local("rows", extensions.Of(rows, extensions.Int));
        _ = extensions.Binding.Local("crate", extensions.Of(extensions.Crate, extensions.Int));
    }

    [Theory]
    [InlineData("var read = rows.Read(3);")]
    [InlineData("func<int, string> read = rows.Read;")]
    public void ACallOfABlocksMethodWithoutTypeParameters_IsRecordedWithWhatItsReceiverClosedTheBlockWith(string statement)
    {
        _ = extensions.Binding.BindStatement(statement);

        Assert.Empty(extensions.Binding.Errors());
        var registry = extensions.Binding.Built.Model.GenericCalls;
        var called = Assert.Single(registry.OfBlocks().Where(method => method.Name == "Read").Distinct());
        var parameter = Assert.Single(called.ClosedBlock!.TypeParametersList);
        Assert.Same(extensions.Int, called.BlockClosing.Apply(parameter, interner: null));
        Assert.DoesNotContain(registry.All(), call => call.Method.Name == "Read");
    }

    [Fact]
    public void ACallOfALessSpecificBlockKeptFromAnAttempt_IsStillRecorded()
    {
        _ = extensions.Binding.BindStatement("var picked = crate.Pick(3);");

        Assert.Empty(extensions.Binding.Errors());
        Assert.Contains(extensions.Binding.Built.Model.GenericCalls.OfBlocks(), method => method.Name == "Pick");
    }

    [Fact]
    public void AReadOfABlocksProperty_IsRecordedWithWhatItsReceiverClosedTheBlockWith()
    {
        _ = extensions.Binding.BindStatement("var size = rows.Size;");

        Assert.Empty(extensions.Binding.Errors());
        var read = Assert.Single(extensions.Binding.Built.Model.GenericCalls.Reads());
        Assert.Equal("Size", read.Property.Name);
        Assert.Same(extensions.Int, read.BlockClosing!.Apply(Assert.Single(read.Block!.TypeParametersList), interner: null));
    }

    [Fact]
    public void AReadOfABlocksPropertyKeptFromAnAttempt_IsStillRecorded()
    {
        _ = extensions.Binding.BindStatement("var picked = crate.Pick(rows.Size);");

        Assert.Empty(extensions.Binding.Errors());
        Assert.Contains(extensions.Binding.Built.Model.GenericCalls.Reads(), read => read.Property.Name == "Size");
    }
}