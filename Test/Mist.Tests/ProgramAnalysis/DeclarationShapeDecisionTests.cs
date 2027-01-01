using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "4")]
public sealed class DeclarationShapeDecisionTests : ProgramModelProbe
{
    public DeclarationShapeDecisionTests()
        : base("MistDeclarationShape_")
    {
    }

    protected override string Fixtures => "";
    protected override string Preamble => "";

    [Fact]
    public void BindingToConstraints_FailedSiblingHasOnlyTheBindingDiagnostic()
    {
        var model = BuildModel("var kin = new Kin<Nothing, Dog>();",
            "public class Kin<T, U> where U : T { } public class Dog { }", "", out var diagnostics);

        var primary = Assert.Single(diagnostics);
        Assert.Equal("MIST0298", primary.Number.Value);
        Assert.Contains("Nothing", primary.Message, StringComparison.Ordinal);
        var sibling = Assert.Single(model.ConstructorConstraintClosures.Closings, c => c.Parameter.Name == "U");
        Assert.Equal("Dog", sibling.Argument.Name);
        var bound = Assert.IsType<TypeConstraint>(Assert.Single(sibling.Parameter.ConstraintsList));
        _ = Assert.IsType<ErrorType>(sibling.Closing.Apply(bound.ConstraintType, model.TypeInterner));

        var findings = new DiagnosticBag();
        _ = ProgramAnalysisRunner.Run(model, findings);
        Assert.Empty(findings.ToImmutableArray());
    }

    [Theory]
    [InlineData("Ranks.Pick", "Grade", "T", "IRank<Grade>")]
    [InlineData("new Tray<Dog>().Put", "Animal", "U", "Dog")]
    public void BindingToConstraints_WrittenAndInferredCallsReportTheSameClosedBound(
        string target, string argument, string parameter, string expectedBound)
    {
        var declarations = target == "Ranks.Pick" ? """
            public abstract IRank<T> { int CompareTo(T other); }
            public class Score : IRank<Score> { public int CompareTo(Score other) { return 0; } }
            public class Grade : IRank<Score> { public int CompareTo(Score other) { return 0; } }
            public class Ranks { public static int Pick<T>(T value) where T : IRank<T> { return 2; } }
            """ : """
            public class Animal { }
            public class Dog : Animal { }
            public class Tray<T> { }
            <T> extension(Tray<T> self) { public int Put<U>(U item) where U : T { return 1; } }
            """;

        string refusal(string arguments)
        {
            var model = BuildModel($"var result = {target}{arguments}(new {argument}());", declarations, "", out var diagnostics);
            Assert.Empty(diagnostics);
            var recorded = Assert.Single(model.ConstructorConstraintClosures.Closings,
                c => c.Parameter.Name == parameter && c.Argument.Name == argument);
            var bound = Assert.IsType<TypeConstraint>(Assert.Single(recorded.Parameter.ConstraintsList));
            Assert.Equal(expectedBound, TypeDisplay.Mist(recorded.Closing.Apply(bound.ConstraintType, model.TypeInterner)));

            var findings = new DiagnosticBag();
            _ = ProgramAnalysisRunner.Run(model, findings);
            var finding = Assert.Single(findings.ToImmutableArray());
            Assert.Equal("MIST0178", finding.Number.Value);
            Assert.Equal(recorded.Node.Span.Start, Assert.IsType<SourceRange>(finding.Location).Offset);
            Assert.Contains($"'{expectedBound}' constraint on type parameter '{parameter}'", finding.Message, StringComparison.Ordinal);
            return finding.Message;
        }

        Assert.Equal(refusal($"<{argument}>"), refusal(""));
    }
}