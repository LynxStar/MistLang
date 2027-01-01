using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

/// <summary>
/// A property pattern reads the property by name on the type, so it follows explicit-closing-implementations
/// Requirement 7.8 as a member access does.
/// </summary>
[Trait("Tier", "1")]
public sealed class QualifiedPatternMemberTests
{
    private readonly QualifiedFixture shape = new();
    private readonly Property count;

    public QualifiedPatternMemberTests()
    {
        count = new Property("Count", shape.Integer, DeclarationFragments.Public) { DeclaringType = shape.Contract, Getter = new PropertyAccessor() };
        shape.Contract.PropertiesList.Add(count);
    }

    [Fact]
    public void AReadTwoClosingsAnswer_IsAmbiguousAtTheMember()
    {
        _ = QualifiedFixture.QualifiedProperty(shape.Concrete, shape.OfInt, "Count", shape.Integer);
        _ = QualifiedFixture.QualifiedProperty(shape.Concrete, shape.OfText, "Count", shape.Integer);
        var pattern = Reading(count, shape.Contract);

        var refused = Assert.Single(QualifiedMemberAnalyzer.Ambiguities(CloneDerivation.Empty, pattern));

        Assert.Equal("MIST0638", refused.Descriptor.Number.Value);
        Assert.Same(pattern.Subpatterns[0].Node, refused.At);
    }

    private PropertyPattern Reading(Property property, IMistType owner)
    {
        var tested = new ComparisonPattern(HandBuiltModel.Node(), shape.Integer, ComparisonKind.Equal, HandBuiltModel.Literal(shape.Integer, 40));
        return new PropertyPattern(HandBuiltModel.Node(), shape.Concrete,
            [new PropertySubpattern(HandBuiltModel.Node(60), property.Name, tested, shape.Integer, new PropertyResult(property, owner, []))]);
    }
}