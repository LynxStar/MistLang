using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "4")]
public sealed class SpanLengthResolutionTests
{
    [Fact]
    public void StandardLengthReadsSelectTheDependentParameter()
    {
        var model = StandardModelProbe.Build("""
            int[] numbers = [1, 2, 3];
            Span<int> s = new Span<int>(numbers);
            ReadOnlySpan<int> r = new ReadOnlySpan<int>(numbers);
            int spanSize = s.Length;
            int readSize = r.Length;
            int arraySize = numbers.Length;
            """, out var diagnostics);

        Assert.DoesNotContain(diagnostics, diagnostic => diagnostic.Number.Value is "MIST0301" or "MIST0302");
        Assert.DoesNotContain(diagnostics, diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        var probe = Assert.IsType<ClassType>(model.TypesByFQN["Probe.Probe"]);
        var body = Assert.Single(probe.MethodsList, method => method.Name == "Run").Body;
        Assert.NotNull(body);
        var locals = body.Statements.OfType<LocalDeclarationStatement>().ToDictionary(local => local.Local.Name);
        check("spanSize", "Standard.Span<,>");
        check("readSize", "Standard.ReadOnlySpan<,>");
        check("arraySize", "Standard.Array<,>");

        void check(string name, string family)
        {
            var type = Assert.IsAssignableFrom<MemberType>(model.TypesByFQN[family]);
            var length = Assert.Single(type.TypeParametersList, parameter => parameter.Name == "Length");
            Assert.True(length.IsDependent);
            var read = Assert.IsType<MemberAccessExpression>(locals[name].Initializer);
            Assert.Same(length, Assert.IsType<TypeResult>(read.Member).Type);
        }
    }
}