using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.GenericDefaultShapes;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class TupleInitializerRefusalTests
{
    [Theory]
    [InlineData("range", false)]
    [InlineData("range", true)]
    [InlineData("enum", false)]
    [InlineData("enum", true)]
    [InlineData("class", false)]
    [InlineData("class", true)]
    [InlineData("parameter", false)]
    [InlineData("parameter", true)]
    public void OnlyOmittedElementsNeedTheirDefault(string element, bool assigns)
    {
        var fragment = new DeclarationFragments();
        var shapes = new GenericDefaultShapes(fragment.Types);
        IMistType first = element switch
        {
            "range" => new HandBuiltRefinements().Refine(shapes.Integer, ComparisonKind.GreaterThan, 0L),
            "enum" => new EnumType("Bare", "Probe", null, null, null),
            "class" => shapes.Connection(),
            _ => Parameter(shapes.Type("Owner")),
        };
        var row = new TupleNewtype("Row", "Probe", null, null);
        var pack = Parameter(row);
        pack.PackKind = TypePackKind.Unbracketed;
        row.Shape = new TupleType([new SpreadType(pack)]);
        var closed = Construct(row, new LiftedType(shapes.Integer, new TypePackValue([first, shapes.String])));
        var field = new Field("tuple\u03bbItem1", first, OwnershipKind.Unrestricted, DeclarationFragments.Public);
        var entry = new ObjectInitializerAssignment(HandBuiltModel.Node(), field.Name, HandBuiltModel.Literal(first), first,
            member: new FieldResult(field, closed, []));
        fragment.Root = DeclarationFragments.Returning(new NewExpression(HandBuiltModel.Node(30), closed, [], null, assigns ? [entry] : [], []));

        var findings = fragment.Run(new DefaultabilityAnalyzer());

        Assert.Equal(assigns ? [] : ["MIST0180"], findings.Select(finding => finding.Number.Value));
        Assert.All(findings, finding => Assert.Equal(31, finding.Position().Start.Column));
    }
}