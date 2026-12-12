using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class CastEmissionTests
{
    private static readonly MistAssembly Source = new("Probe", MistAssemblyKind.Self);
    private readonly HandBuiltModel model = new();

    [Theory]
    [InlineData("String", "(pattern).ToString()")]
    [InlineData("Tag", "((global::Probe.Tag)((pattern).ToString()))")]
    [InlineData("Feet", "((global::Probe.Feet)((global::Probe.Meters)((pattern).ToString())))")]
    public void ACastReachingStringFromARegexReadsThePattern(string destination, string expected)
    {
        var regex = model.Type("Regex");
        var text = model.Type("String");
        var regexToString = HandBuiltModel.Conversion(regex, regex, text, isImplicit: false, isIntrinsic: true);
        var node = HandBuiltModel.Node();
        var pattern = new LocalReferenceExpression(node, new LocalVariable("pattern", regex));
        var meters = Class("Meters");
        var tag = Class("Tag");
        var feet = Class("Feet");
        _ = HandBuiltModel.Conversion(meters, text, meters);

        IMistType target = destination switch
        {
            "Tag" => tag,
            "Feet" => feet,
            _ => text,
        };
        var operators = target switch
        {
            _ when ReferenceEquals(target, tag) => new[] { Conversion(tag, text) },
            _ when ReferenceEquals(target, feet) => new[] { Conversion(feet, meters) },
            _ => [new ConversionFunction(regexToString, regex, text)],
        };
        var cast = new CastExpression(node, pattern, target, operators, target);
        var diagnostics = new DiagnosticBag();

        Assert.Equal(expected, BodyEmitter.Render(cast, diagnostics));
        Assert.Empty(diagnostics.ToImmutableArray());
    }

    [Fact]
    public void ANewtypeConversionEntersTheSelectedUnionCarrier()
    {
        var point = HandBuiltModel.Struct("Point");
        point.Assembly = Source;
        var position = HandBuiltModel.Struct("Position");
        position.CloneSource = point;
        position.CloneSourceType = point;
        var cast = new CastOperator(point, new Parameter("value", position), isImplicit: true, new MemberModifiers { IsStatic = true })
        {
            DeclaringType = position,
            CopiesClone = true,
        };
        var node = HandBuiltModel.Node();
        var operand = new LocalReferenceExpression(node, new LocalVariable("position", position));
        var target = new UnionType([Class("Entity"), point]);
        var expression = new ImplicitConversionExpression(node, operand, target, [new ConversionFunction(cast, position, point)]);

        Assert.Equal("((Union_Entity_Point)(((global::Probe.Point)(position))))", BodyEmitter.Render(expression, new DiagnosticBag()));
    }

    private static ClassType Class(string name)
    {
        var type = HandBuiltModel.Class(name);
        type.Assembly = Source;
        return type;
    }

    private static ConversionFunction Conversion(ClassType target, IMistType parameter)
    {
        return new ConversionFunction(HandBuiltModel.Conversion(target, parameter, target, isImplicit: false), parameter, target);
    }
}