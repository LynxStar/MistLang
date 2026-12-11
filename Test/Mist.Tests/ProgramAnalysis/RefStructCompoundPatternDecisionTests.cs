using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class RefStructCompoundPatternDecisionTests
{
    private readonly HandBuiltModel model = new();
    private readonly StructType cursor = new("Cursor", "Probe", new Scope(null), null, null) { Modifiers = new MemberModifiers { IsRef = true } };
    private readonly AbstractType counted = new("ICounted", "Probe", new Scope(null), null, null);

    public RefStructCompoundPatternDecisionTests()
    {
        cursor.BaseAbstractTypes.Add(counted);
        DeclareCount(cursor);
        DeclareCount(counted);
    }

    [Theory]
    [InlineData("and-first")]
    [InlineData("and-last")]
    [InlineData("or-first")]
    [InlineData("or-last")]
    [InlineData("property")]
    public void TestingARefStructAgainstAnImplementedAbstractInsideACompoundPatternIsRefusedAtTheTypeTest(string shape)
    {
        var refusal = Assert.Single(Analyze(shape, counted));

        Assert.Equal("MIST0250", refusal.Number.Value);
        Assert.Equal(DiagnosticSeverity.Error, refusal.Severity);
        Assert.Equal(38, refusal.Position().Start.Column);
        Assert.Collection(refusal.Arguments,
            source => Assert.Equal("<synthetic>:Probe.Cursor", Assert.IsType<TypeValue>(source).Identity),
            target => Assert.Equal("<synthetic>:Probe.ICounted", Assert.IsType<TypeValue>(target).Identity));
    }

    [Theory]
    [InlineData("and-last")]
    [InlineData("or-last")]
    [InlineData("property")]
    public void TestingARefStructAgainstItsOwnTypeInsideACompoundPatternIsAdmitted(string shape)
    {
        Assert.Empty(Analyze(shape, cursor));
    }

    private void DeclareCount(MemberType owner)
    {
        owner.PropertiesList.Add(new Property("Count", model.Type("Int32"), default)
        {
            DeclaringType = owner,
            Getter = new PropertyAccessor { IsAuto = owner is StructType },
        });
    }

    private IReadOnlyList<Diagnostic> Analyze(string shape, MemberType tested)
    {
        var typeTest = new TypeTestPattern(HandBuiltModel.Node(37), tested, binding: null);
        var guard = CountPattern(cursor, offset: shape.EndsWith("-first", StringComparison.Ordinal) ? 55 : 19);
        Pattern pattern = shape switch
        {
            "and-first" => new ConjunctionPattern(HandBuiltModel.Node(12), cursor, [typeTest, guard]),
            "and-last" => new ConjunctionPattern(HandBuiltModel.Node(12), cursor, [guard, typeTest]),
            "or-first" => new DisjunctionPattern(HandBuiltModel.Node(12), cursor, [typeTest, guard]),
            "or-last" => new DisjunctionPattern(HandBuiltModel.Node(12), cursor, [guard, typeTest]),
            "property" => CountPattern(tested, offset: 37, typeTest),
            _ => throw new ArgumentOutOfRangeException(nameof(shape)),
        };
        var scrutinee = new LocalReferenceExpression(HandBuiltModel.Node(3), new LocalVariable("value", cursor));
        var root = new IsPatternExpression(HandBuiltModel.Node(3), scrutinee, pattern, model.Type("Boolean"));

        return model.Analyze(new RefStructPositionAnalyzer(), root);
    }

    private static PropertyPattern CountPattern(MemberType owner, int offset, TypeTestPattern? typeTest = null)
    {
        var count = owner.PropertiesList.Single();
        var comparison = new ComparisonPattern(HandBuiltModel.Node(offset + 10), count.Type, ComparisonKind.Equal,
            HandBuiltModel.Literal(count.Type, 0L, offset + 10));
        var subpattern = new PropertySubpattern(HandBuiltModel.Node(offset + 3), count.Name, comparison, count.Type, new PropertyResult(count, owner, []));
        return new PropertyPattern(typeTest?.Node ?? HandBuiltModel.Node(offset), owner, [subpattern], typeTest: typeTest);
    }
}