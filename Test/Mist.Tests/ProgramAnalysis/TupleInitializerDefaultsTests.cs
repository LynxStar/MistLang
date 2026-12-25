using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.GenericDefaultShapes;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class TupleInitializerDefaultsTests
{
    [Theory]
    [InlineData("range", false, false)]
    [InlineData("range", false, true)]
    [InlineData("range", true, false)]
    [InlineData("range", true, true)]
    [InlineData("enum", false, false)]
    [InlineData("enum", false, true)]
    [InlineData("enum", true, false)]
    [InlineData("enum", true, true)]
    [InlineData("class", false, false)]
    [InlineData("class", false, true)]
    [InlineData("class", true, false)]
    [InlineData("class", true, true)]
    [InlineData("parameter", false, false)]
    [InlineData("parameter", false, true)]
    [InlineData("parameter", true, false)]
    [InlineData("parameter", true, true)]
    public void AnInitializerReplacesEveryElementWithoutAUsableDefault(string element, bool spread, bool assigns)
    {
        var shapes = new GenericDefaultShapes();
        IMistType first = element switch
        {
            "range" => new HandBuiltRefinements().Refine(shapes.Integer, ComparisonKind.GreaterThan, 0L),
            "enum" => new EnumType("Bare", "Probe", null, null, null),
            "class" => shapes.Connection(),
            _ => Parameter(shapes.Type("Owner")),
        };
        var row = new TupleNewtype("Row", "Probe", null, null);
        IMistType closed = row;
        if(spread)
        {
            var pack = Parameter(row);
            pack.PackKind = TypePackKind.Unbracketed;
            row.Shape = new TupleType([new SpreadType(pack)]);
            closed = Construct(row, new LiftedType(shapes.Integer, new TypePackValue([first, shapes.String])));
        }
        else
        {
            row.Shape = new NamedTupleType(new TupleType([first, shapes.String]), ["Head", "Tail"]);
        }

        var field = new Field(spread ? "tuple\u03bbItem1" : "tuple\u03bbNamed_Head", first,
            OwnershipKind.Unrestricted, DeclarationFragments.Public);

        Assert.Equal(assigns, StorageDefaults.Constructs(closed, assigns ? [field] : []));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ASpreadRequiresTheDefaultConstraintForEveryOmittedElement(bool constrained)
    {
        var shapes = new GenericDefaultShapes();
        var pack = Parameter(shapes.Type("Owner"), defaultConstrained: constrained);
        pack.PackKind = TypePackKind.Unbracketed;
        var row = new TupleNewtype("Row", "Probe", null, null)
        {
            Shape = new TupleType([shapes.Integer, new SpreadType(pack)]),
        };

        Assert.Equal(constrained, StorageDefaults.Constructs(row, []));
    }
}