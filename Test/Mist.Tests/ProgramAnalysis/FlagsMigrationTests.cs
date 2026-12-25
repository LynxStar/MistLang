using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class FlagsMigrationTests
{
    private readonly FlagsFragments f = new();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EmptyAndNonemptyFlagLiteralsAreRefused(bool nonempty)
    {
        var literal = new FlagsLiteralExpression(HandBuiltModel.Node(37), nonempty ? [HandBuiltModel.Literal(f.Access, 1)] : [], f.Access);
        var finding = Assert.Single(f.Built.Analyze(new FlagReadAnalyzer(), literal));
        Assert.Equal("MIST0731", finding.Number.Value);
        Assert.Contains("join members with '|'", finding.Message, StringComparison.Ordinal);
        Assert.Equal(38, finding.Position().Start.Column);
    }

    [Fact]
    public void AStructRepresentedPackedEnumIsRefusedAsAnAttributeArgument()
    {
        var owner = HandBuiltModel.Class("Holder");
        f.Access.Packing = new PackedRegion(HandBuiltModel.Node(), true, 9, null);
        f.Access.WhyNotAmbient = () => "C# enums have at most 64 bits";
        owner.DeclaredAttributesList.Add(new DeclaredAttribute(HandBuiltModel.Node(), HandBuiltModel.Class("MarkerAttribute"),
            [HandBuiltModel.Literal(f.Access, 1)], []));

        var finding = Assert.Single(f.Built.Analyze(new FlagReadAnalyzer(), types: [owner]));
        Assert.Equal("MIST0730", finding.Number.Value);
        Assert.Contains("C# attribute arguments", finding.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("type")]
    [InlineData("field")]
    [InlineData("property")]
    [InlineData("method")]
    [InlineData("parameter")]
    public void AttributeFlagLiteralsAreRefusedAtTheirWrittenValue(string location)
    {
        var owner = HandBuiltModel.Class("Holder");
        var literal = new FlagsLiteralExpression(HandBuiltModel.Node(37), [], f.Access);
        var attribute = new DeclaredAttribute(HandBuiltModel.Node(), HandBuiltModel.Class("MarkerAttribute"), [literal], []);
        var field = new Field("Value", f.Access, default, default);
        var property = new Property("Item", f.Access, default);
        var parameter = new Parameter("value", f.Access);
        var method = new Method("Call", f.Integer, [parameter], default);
        owner.FieldsList.Add(field);
        owner.PropertiesList.Add(property);
        owner.MethodsList.Add(method);
        var attributes = location switch
        {
            "field" => field.DeclaredAttributesList,
            "property" => property.DeclaredAttributesList,
            "method" => method.DeclaredAttributesList,
            "parameter" => parameter.DeclaredAttributesList,
            _ => owner.DeclaredAttributesList,
        };
        attributes.Add(attribute);

        var finding = Assert.Single(f.Built.Analyze(new FlagReadAnalyzer(), types: [owner]));
        Assert.Equal("MIST0731", finding.Number.Value);
        Assert.Equal(38, finding.Position().Start.Column);
    }
}