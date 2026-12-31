using Mist.Common.Diagnostics;
using Mist.Tests.Helpers;

namespace Mist.Tests.Construction;

[Trait("Tier", "3")]
public sealed class ExchangeBindingTests : ProgramModelProbe
{
    public ExchangeBindingTests()
        : base("MistExchangeBinding_")
    {
    }

    protected override string Fixtures { get; } = """
        public class Node
        {
            public int Value;
            public Node? Next;

            public Node(int value, Node? next)
            {
                this.Value = value;
                this.Next = next;
            }
        }

        public owned class Cell
        {
            public Cell? Next;

            public Cell()
            {
                this.Next = void;
            }
        }
        """;

    protected override string Preamble { get; } = "var holder = new Node(1, void); var a = 1; var b = 2; var cell = new Cell();";

    [Fact]
    public void AnExchangeWidensItsLocalOperandForWhatFollows()
    {
        var errors = BuildRun("Node? cur = holder; cur ??= new Node(0, void); cur := cur.Next; var after = cur.Next;").Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);

        Assert.Equal("MIST0301", Assert.Single(errors).Number.Value);
    }
}