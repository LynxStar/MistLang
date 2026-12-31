using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "3")]
public sealed class UsingResolutionTests : ProgramModelProbe
{
    private const string Library = """
        namespace Library.Extensions;

        extension(int self)
        {
            public int Sides()
            {
                return 4;
            }
        }
        """;

    public UsingResolutionTests()
        : base("MistUsing_")
    {
    }

    protected override string Fixtures { get; } = "";

    protected override string Preamble { get; } = "";

    private static string Program(string statement, string usings = "")
    {
        return $$"""
            {{usings}}
            namespace Probe;

            public class Outer
            {
                public class Inner
                {
                }
            }

            public class Probe
            {
                public static void Run()
                {
                    {{statement}}
                }
            }
            """;
    }

    [Fact]
    public void ANamespaceALaterUnitOrTheAmbientProjectionDeclaresIsImported()
    {
        _ = Build(
            Program("Int32 square = 0; Int32 count = square.Sides();"),
            Library,
            out var diagnostics,
            globalUsings: ["Standard", "Library.Extensions"]);

        Assert.Empty(diagnostics);
    }

    [Fact]
    public void AFilesUsingOfANamespaceTheProgramHasIsAdmitted()
    {
        const string usings = """
            using Standard;
            using Standard;
            using Probe;
            using Library;
            using Library.Extensions;
            """;

        _ = Build(Program("Int32 square = 0; Int32 count = square.Sides();", usings), Library, out var diagnostics);

        Assert.Empty(diagnostics);
    }
}