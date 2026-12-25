using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class ExtensionPropertyAccessTests
{
    private readonly HandBuiltModel model = new();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AWriteToAGetterOnlyExtensionPropertyIsRefusedAtTheAccess(bool compound)
    {
        var access = Access();
        var value = HandBuiltModel.Literal(access.Type, 1);
        var node = HandBuiltModel.Node();
        Expression write = compound
            ? new CompoundAssignmentExpression(node, access, BinaryOperatorKind.Add, value, access.Type, null, IncrementForm.None)
            : new AssignmentExpression(node, access, value, access.Type);

        var finding = Assert.Single(model.Analyze(new AccessorAnalyzer(), write));
        Assert.Equal("MIST0644", finding.Number.Value);
        Assert.Equal(access.Node.Span.Start + 1, finding.Position().Start.Column);
        Assert.Equal(new NameValue(access.Property.Name), Assert.Single(finding.Arguments));
    }

    [Fact]
    public void ReadingTheGetterIsAdmitted()
    {
        Assert.Empty(model.Analyze(new AccessorAnalyzer(), Access()));
    }

    [Fact]
    public void WritingToAnExtensionPropertyWithAnInvalidDeclarationIsLeftToTheDeclarationRule()
    {
        var access = Access(new PropertyAccessor { Body = HandBuiltModel.Block() });
        var write = new AssignmentExpression(HandBuiltModel.Node(), access, HandBuiltModel.Literal(access.Type, 1), access.Type);

        Assert.Empty(model.Analyze(new AccessorAnalyzer(), write));
    }

    private ExtensionPropertyAccessExpression Access(PropertyAccessor? setter = null)
    {
        var type = model.Type("Int32");
        var property = new Property("Value", type, default)
        {
            Getter = new PropertyAccessor { ExpressionBody = HandBuiltModel.Literal(type, 0) },
            Setter = setter,
        };
        return new ExtensionPropertyAccessExpression(HandBuiltModel.Node(20), HandBuiltModel.Literal(type, 0), property, "Carrier", type);
    }
}