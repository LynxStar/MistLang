using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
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
    [InlineData("Tag", "((Probe.Tag)((pattern).ToString()))")]
    [InlineData("Feet", "((Probe.Feet)((Probe.Meters)((pattern).ToString())))")]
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

    [Theory]
    [InlineData(MistAssemblyKind.Ambient, false, "(((Probe.Day)(99)) switch { var __e1 when System.Enum.IsDefined(__e1) => __e1, _ => (Probe.Day?)null })")]
    [InlineData(MistAssemblyKind.Ambient, true, "((Probe.Day?)(99))")]
    [InlineData(MistAssemblyKind.Self, false, "((Probe.Day?)(99))")]
    public void AnEnumLookupKeepsOnlyAValueAMemberHoldsUnlessTheClrEnumCombinesMembers(MistAssemblyKind assembly, bool flags, string expected)
    {
        var integer = model.Type("Int32");
        var day = HandBuiltModel.Enum("Day", integer);
        day.Assembly = new MistAssembly("Probe", assembly);
        day.AttributesList.AddRange(flags ? [new AttributeData(new ClassType("FlagsAttribute", "System", new Scope(null), null, null), [], [])] : []);
        var optional = model.Interner.GetOrCreateUnionType([day, model.Type("Void")]);
        var cast = new CastExpression(HandBuiltModel.Node(), HandBuiltModel.Literal(integer, 99), day, [], optional);
        var diagnostics = new DiagnosticBag();

        BodyEmitter.ResetTemporaries();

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

        Assert.Equal("((Union_Entity_Point)(((Probe.Point)(position))))", BodyEmitter.Render(expression, new DiagnosticBag()));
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