using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

public sealed class AsyncBindingTests
{
    private const string Fixtures = """
        public class Helpers
        {
            public static int ComputeSync() { return 1; }

            public static async int ComputeAsync() { return 2; }

            public static async void LogAsync() { }
        }
        """;

    [Theory]
    [Trait("Tier", "3")]
    [InlineData("var x = Helpers.ComputeAsync();", true, true)]
    [InlineData("var x = await Helpers.ComputeAsync();", false, false)]
    [InlineData("func<Task<int>> f = async () => await Helpers.ComputeAsync();", false, true)]
    [InlineData("var b = async { return await Helpers.ComputeAsync(); };", false, true)]
    public void ACallRecordsWhetherItIsBoundInAnAsyncContext(string statement, bool isAsync, bool inAsync)
    {
        var call = Mist.ProgramAnalysis.BodyWalker.DescendantsAndSelf(InitializerIn(statement, isAsync)).OfType<InvocationExpression>()
            .Single(invocation => invocation.Method?.Name == "ComputeAsync");

        Assert.Equal(inAsync, call.InAsyncContext);
    }

    private static Expression InitializerIn(string statement, bool isAsync)
    {
        var kind = isAsync ? "async void" : "void";
        var types = $$"""
            {{Fixtures}}

            public class Host
            {
                public static {{kind}} Run()
                {
                    {{statement}}
                }
            }
            """;

        var model = StandardModelProbe.Build("", out var diagnostics, types);

        Assert.Empty(diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error));

        var host = Assert.IsType<ClassType>(model.TypesByFQN["Probe.Host"]);
        var body = host.MethodsList.Single(method => method.Name == "Run").Body;

        Assert.NotNull(body);

        var declaration = body.Statements.OfType<LocalDeclarationStatement>().Last();
        Assert.NotNull(declaration.Initializer);

        return declaration.Initializer;
    }
}