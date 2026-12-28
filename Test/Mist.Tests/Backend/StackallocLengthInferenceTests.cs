using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Tests.Backend;

public sealed class StackallocLengthInferenceTests : ProgramModelProbe
{
    public StackallocLengthInferenceTests()
        : base("MistStackallocLength_")
    {
    }

    protected override string Fixtures { get; } = "";

    protected override string Preamble { get; } = "";

    [Theory]
    [InlineData("var", "Standard.Span<,>")]
    [InlineData("Standard.ReadOnlySpan<int, unknown>", "Standard.ReadOnlySpan<,>")]
    [Trait("Tier", "3")]
    public void ComputedSizesRetainTheirInvocationAndCloseTheLength(string target, string family)
    {
        var model = Build(Source($"{target} actual = stackalloc int[Size()];"), out var diagnostics);

        Assert.Empty(diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error));

        var allocation = Assert.IsType<StackallocExpression>(Assert.Single(Declarations(model)).Initializer);
        var result = Assert.IsType<ConstructedType>(allocation.Type);
        var length = Assert.IsType<CapturedValue>(result.TypeArguments[1]);
        var invocation = Assert.IsType<InvocationExpression>(allocation.Size);

        Assert.Equal(family, result.Definition.FullyQualifiedName);
        Assert.Same(model.TypesByFQN["Standard.Int32"], length.Domain);
        Assert.Same(invocation, Assert.Single(allocation.Captures).Initializer);
        Assert.NotNull(invocation.Method);
        Assert.Equal("Size", invocation.Method.Name);
        Assert.Empty(invocation.Arguments);
    }

    [Theory]
    [InlineData("-1")]
    [InlineData("2147483648")]
    [Trait("Tier", "3")]
    public void NegativeAndOversizedLengthsCloseTheLengthAsValuesRatherThanTruncating(string size)
    {
        var model = Build(Source($"var actual = stackalloc int[{size}];"), out var diagnostics);

        Assert.Empty(diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error));

        var allocation = Assert.IsType<StackallocExpression>(Assert.Single(Declarations(model)).Initializer);
        var result = Assert.IsType<ConstructedType>(allocation.Type);
        var length = Assert.IsType<CapturedValue>(result.TypeArguments[1]);

        Assert.Same(model.TypesByFQN["Standard.Int32"], length.Domain);
        Assert.Same(allocation.Size, length.Capture.Initializer);
    }

    private static LocalDeclarationStatement[] Declarations(ProgramModelClass model)
    {
        var probe = Assert.IsType<ClassType>(model.TypesByFQN["Probe.Probe"]);
        var body = probe.MethodsList.Single(method => method.Name == "Run").Body;
        Assert.NotNull(body);

        return body.Statements.OfType<LocalDeclarationStatement>().ToArray();
    }

    private static string Source(string statements)
    {
        return $$"""
            namespace Probe;
            public class Probe
            {
                public static void Run()
                {
                    {{statements}}
                }

                public static int Size() { return 2; }
            }
            """;
    }
}