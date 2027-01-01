using Mist.ProgramModel;

using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

public sealed class CastSelectionTests
{
    [Theory]
    [Trait("Tier", "1")]
    [InlineData("Celsius", "Kelvin", "Celsius", false)]
    [InlineData("Weight", "Kelvin", "Weight", false)]
    [InlineData("Celsius", "Fahrenheit", "Celsius", true)]
    [InlineData("Meters", "Feet", "Feet", true)]
    [InlineData("Car", "Label", "Vehicle", true)]
    public void AnExplicitCast_SelectsTheOperatorFromTheAppropriateDeclaration(
        string source, string destination, string owner, bool isImplicit)
    {
        var model = new HandBuiltModel();
        var celsius = HandBuiltModel.Class("Celsius");
        var weight = HandBuiltModel.Class("Weight");
        var kelvin = HandBuiltModel.Class("Kelvin");
        var fahrenheit = HandBuiltModel.Class("Fahrenheit");
        var meters = HandBuiltModel.Class("Meters");
        var feet = HandBuiltModel.Class("Feet");
        var vehicle = HandBuiltModel.Class("Vehicle");
        var car = HandBuiltModel.Class("Car", vehicle);
        var label = HandBuiltModel.Class("Label");
        var types = new[] { celsius, weight, kelvin, fahrenheit, meters, feet, vehicle, car, label }
            .ToDictionary(type => type.Name);
        var expected = new Dictionary<(string, string), CastOperator>
        {
            [("Celsius", "Kelvin")] = HandBuiltModel.Conversion(celsius, celsius, kelvin, isImplicit: false),
            [("Weight", "Kelvin")] = HandBuiltModel.Conversion(weight, weight, kelvin, isImplicit: false),
            [("Celsius", "Fahrenheit")] = HandBuiltModel.Conversion(celsius, celsius, fahrenheit),
            [("Meters", "Feet")] = HandBuiltModel.Conversion(feet, meters, feet),
            [("Car", "Label")] = HandBuiltModel.Conversion(vehicle, vehicle, label),
        };

        var choice = Assert.Single(CastOperatorSelection.Best(types[source], types[destination], model.Interner));

        Assert.Same(expected[(source, destination)], choice.Operator);
        Assert.Same(types[owner], choice.Operator.DeclaringType);
        Assert.Same(source == "Car" ? vehicle : types[source], choice.Parameter);
        Assert.Same(types[destination], choice.Result);
        Assert.Equal(isImplicit, choice.Operator.IsImplicit);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AnInheritanceDowncast_SelectsNoOperator()
    {
        var model = new HandBuiltModel();
        var measurement = HandBuiltModel.Class("Measurement");
        var weight = HandBuiltModel.Class("Weight", measurement);
        _ = HandBuiltModel.Conversion(weight, weight, HandBuiltModel.Class("Kelvin"), isImplicit: false);

        Assert.Empty(CastOperatorSelection.Best(measurement, weight, model.Interner));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ACastWithNoConversionAvailable_SelectsNoOperatorAndIsNotRefused()
    {
        var f = new BindingFragments();
        var kelvin = f.DeclareClass("Kelvin");
        var celsius = f.DeclareClass("Celsius");
        _ = HandBuiltModel.Conversion(celsius, celsius, kelvin, isImplicit: false);
        _ = f.Local("unrelated", HandBuiltModel.Class("Unrelated"));

        var cast = f.BindExpression<CastExpression>("(Kelvin)unrelated");

        Assert.False(f.Diagnostics.HasErrors);
        Assert.Null(cast.Operator);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ACast_TypesTheExpressionAsItsTarget()
    {
        var f = new BindingFragments();
        var kelvin = f.DeclareClass("Kelvin");
        var celsius = f.DeclareClass("Celsius");
        _ = HandBuiltModel.Conversion(celsius, celsius, kelvin, isImplicit: false);
        _ = f.Local("celsius", celsius);

        var local = f.BindStatement<LocalDeclarationStatement>("var k = (Kelvin)celsius;");

        Assert.Same(kelvin, local.Local.Type);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("(Rank)1")]
    [InlineData("(Rank)Rival.One")]
    public void ACastToAnEnumFromAValue_IsTheLookupAnsweringTheOptionalEnum(string expression)
    {
        var f = new BindingFragments();
        var rank = f.DeclareEnum("Rank", "Low", 1);
        _ = f.DeclareEnum("Rival", "One", 1);

        var cast = f.BindExpression<CastExpression>(expression);

        Assert.Same(rank, cast.TargetType);
        Assert.Same(rank, OptionalUnion.InnerType(cast.Type));
        Assert.Same(f.Built.Type("Int32"), cast.LookupParameterType);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ACastToAnEnumFromTheEnum_IsNoLookup()
    {
        var f = new BindingFragments();
        var rank = f.DeclareEnum("Rank", "Low", 1);

        var cast = f.BindExpression<CastExpression>("(Rank)Rank.Low");

        Assert.Same(rank, cast.Type);
        Assert.Null(cast.LookupParameterType);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ACastWhoseOperandReachesTheParameterByADeclaredImplicit_CallsTheOperator()
    {
        var f = new BindingFragments();
        var feet = f.DeclareClass("Feet");
        var meters = f.DeclareClass("Meters");
        var reading = f.DeclareClass("Reading");
        var outer = HandBuiltModel.Conversion(feet, meters, feet);
        var inner = HandBuiltModel.Conversion(reading, reading, meters);
        _ = f.Local("reading", reading);

        var cast = f.BindExpression<CastExpression>("(Feet)reading");

        Assert.Same(outer, cast.Operator);
        Assert.Same(meters, cast.ParameterType);
        Assert.Same(feet, cast.Type);
        Assert.Same(inner, Assert.IsType<ImplicitConversionExpression>(cast.Operand).Operator);
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(2, "Byte")]
    [InlineData(300, "Int64")]
    public void ACastOfAnIntegerConstant_CallsTheOperatorWhoseParameterItFitsNarrowest(int value, string expectedParameterType)
    {
        var model = new HandBuiltModel();
        var bin = HandBuiltModel.Class("Bin");
        foreach(var parameter in new[] { "String", "Int64", "Byte" })
        {
            _ = HandBuiltModel.Conversion(bin, model.Type(parameter), bin, isImplicit: false);
        }

        var choice = Assert.Single(CastOperatorSelection.Best(model.Type("Int32"), bin, model.Interner, value));

        Assert.Same(model.Type(expectedParameterType), choice.Parameter);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("(Gauge)small", null)]
    [InlineData("(Gauge)(short)small", "Int16")]
    public void BetweenIntegralParametersNeitherContaining_TheCastTiesUntilTheOperandChooses(
        string expression, string? expectedParameterType)
    {
        var f = new BindingFragments();
        var gauge = f.DeclareClass("Gauge");
        _ = HandBuiltModel.Conversion(gauge, f.Built.Type("UInt32"), gauge, isImplicit: false);
        _ = HandBuiltModel.Conversion(gauge, f.Built.Type("Int16"), gauge, isImplicit: false);
        _ = f.Local("small", f.Built.Type("Byte"));

        var cast = f.BindExpression<CastExpression>(expression);

        Assert.Equal(expectedParameterType, cast.Operator?.SourceParameter.Type.Name);
        Assert.Equal(expectedParameterType is null ? 2 : 0, cast.AmbiguousOperators.Count);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AnOperatorAnsweringTheWrittenType_OutranksOneWideningIntoIt()
    {
        var model = new HandBuiltModel();
        var tally = HandBuiltModel.Class("Tally");
        var wide = model.Type("Int64");
        _ = HandBuiltModel.Conversion(tally, tally, model.Type("Int32"));
        var exact = HandBuiltModel.Conversion(tally, tally, wide);

        Assert.Same(exact, Assert.Single(CastOperatorSelection.Best(tally, wide, model.Interner)).Operator);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("(double)tally")]
    [InlineData("(Fathom)sounding")]
    [InlineData("(Anchor)link")]
    public void EquallyGoodOperators_AreRecordedAsATieAndNoneIsCalled(string expression)
    {
        var f = new BindingFragments();
        var tally = f.DeclareClass("Tally");
        _ = HandBuiltModel.Conversion(tally, tally, f.Built.Type("Int32"));
        _ = HandBuiltModel.Conversion(tally, tally, f.Built.Type("Int64"));
        _ = f.Local("tally", tally);
        var fathom = f.DeclareClass("Fathom");
        var sounding = f.DeclareClass("Sounding");
        foreach(var unit in new[] { "Meters", "Yards" })
        {
            var type = f.DeclareClass(unit);
            _ = HandBuiltModel.Conversion(fathom, type, fathom, isImplicit: false);
            _ = HandBuiltModel.Conversion(sounding, sounding, type);
        }

        _ = f.Local("sounding", sounding);
        var anchor = f.DeclareClass("Anchor");
        var link = f.DeclareClass("Link");
        _ = HandBuiltModel.Conversion(link, link, anchor, isImplicit: false);
        _ = HandBuiltModel.Conversion(anchor, link, anchor, isImplicit: false);
        _ = f.Local("link", link);

        var cast = f.BindExpression<CastExpression>(expression);

        Assert.Null(cast.Operator);
        Assert.Equal(2, cast.AmbiguousOperators.Count);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void ACastTheValueAlreadySatisfies_CallsNoOperatorAmongSeveralThatWidenIntoIt()
    {
        var model = new HandBuiltModel();
        var celsius = HandBuiltModel.Class("Celsius");
        _ = HandBuiltModel.Conversion(celsius, celsius, HandBuiltModel.Class("Fahrenheit"));
        _ = HandBuiltModel.Conversion(celsius, celsius, HandBuiltModel.Class("Kelvin"), isImplicit: false);

        Assert.Empty(CastOperatorSelection.Best(celsius, UnknownType.Instance, model.Interner));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ACastCallingAnOperatorWhoseResultWidensIntoTheTarget_IsTypedAsThatResult()
    {
        var f = new BindingFragments();
        var measurement = f.DeclareClass("Measurement");
        var weight = f.DeclareClass("Weight", measurement);
        var scale = f.DeclareClass("Scale");
        _ = HandBuiltModel.Conversion(scale, scale, weight, isImplicit: false);
        _ = f.Local("scale", scale);

        var cast = f.BindExpression<CastExpression>("(Measurement)scale");

        Assert.Same(measurement, cast.TargetType);
        Assert.Same(weight, cast.Type);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ACastToAConstructedType_CallsItsOperatorSubstitutedThroughItsArguments()
    {
        var f = new BindingFragments();
        var box = f.DeclareClass("Box<>");
        var t = box.AddTypeParameter("T");
        var open = f.Built.Interner.GetOrCreateConstructedType(box, [t]);
        var conversion = HandBuiltModel.Conversion(box, t, open, isImplicit: false);

        var cast = f.BindExpression<CastExpression>("(Box<int>)7");

        Assert.Same(conversion, cast.Operator);
        Assert.Same(f.Built.Type("Int32"), cast.ParameterType);
        var result = Assert.IsType<ConstructedType>(cast.Type);
        Assert.Same(box, result.Definition);
        Assert.Same(f.Built.Type("Int32"), Assert.Single(result.TypeArguments));
    }
}