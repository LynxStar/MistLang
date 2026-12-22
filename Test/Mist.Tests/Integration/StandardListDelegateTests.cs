using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Integration;

[Trait("Tier", "3")]
public sealed class StandardListDelegateTests
{
    [Theory]
    [InlineData("func<int, bool> kept = x => x > 0; var found = xs.FindAll(kept);")]
    [InlineData("var found = xs.FindAll(x => x > 0);")]
    [InlineData("var found = xs.FindAll(Picker.Positive);")]
    public void TheRealListTakesThePredicateItsClrMemberTakes(string statements)
    {
        var model = StandardModelProbe.Build(
            "var xs = new List<int>(); " + statements, out var binding,
            "public class Picker { public static bool Positive(int x) { return x > 0; } }");

        Assert.DoesNotContain(binding, diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        var call = SourceBodies.Of(model).SelectMany(body => BodyWalker.DescendantsAndSelf(body.Root))
            .OfType<InvocationExpression>().Single(call => call.Method?.Name == "FindAll");
        var match = Assert.IsType<FunctionType>(Assert.Single(call.Method!.ParametersList).Type);
        Assert.StartsWith("System.Predicate", match.ClrDelegateType?.FullyQualifiedName, StringComparison.Ordinal);
    }
}