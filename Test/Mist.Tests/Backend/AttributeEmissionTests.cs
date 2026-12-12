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
public sealed class AttributeEmissionTests
{
    private static readonly MistAssembly Source = new("Probe", MistAssemblyKind.Self);
    private readonly HandBuiltModel model = new();

    [Fact]
    public void AttributesAreEmittedInOrderOnSeparateLines()
    {
        Assert.Equal("[global::System.MarkAttribute]\n[global::System.ProxyAttribute]\n", Render(
            new DeclaredAttribute(Type("MarkAttribute"), [], []),
            new DeclaredAttribute(Type("ProxyAttribute"), [], [])));
    }

    [Fact]
    public void ParameterAttributesAreEmittedInline()
    {
        var parameter = new Parameter("given", model.Type("Int32"));
        parameter.DeclaredAttributesList.Add(new DeclaredAttribute(Type("MarkAttribute"), [], []));

        Assert.Equal("[global::System.MarkAttribute] int given", ParameterEmitter.Emit([parameter], new DiagnosticBag()));
    }

    [Fact]
    public void PositionalArgumentsKeepTheirOrderBeforeNamedArguments()
    {
        var integer = model.Type("Int32");
        var attribute = new DeclaredAttribute(Type("RangeAttribute"),
            [HandBuiltModel.Literal(integer, 0), HandBuiltModel.Literal(integer, 100)],
            [("Label", HandBuiltModel.Literal(model.Type("String"), "x"))]);

        Assert.Equal("[global::System.RangeAttribute(0, 100, Label = \"x\")]\n", Render(attribute));
    }

    [Theory]
    [InlineData(false, "int")]
    [InlineData(true, "global::System.Box<int>")]
    public void ATypeArgumentBecomesTypeof(bool constructed, string expected)
    {
        var integer = model.Type("Int32");
        IMistType type = constructed ? new ConstructedType(Type("Box<>"), [integer]) : integer;
        var argument = new TypeLiteralExpression(HandBuiltModel.Node(), type, model.Type("Type"));

        Assert.Equal($"[global::System.ProxyAttribute(typeof({expected}))]\n", Render(new DeclaredAttribute(Type("ProxyAttribute"), [argument], [])));
    }

    [Fact]
    public void AGenericAttributeKeepsItsTypeArgument()
    {
        var type = new ConstructedType(Type("TypedAttribute<>"), [model.Type("Int32")]);

        Assert.Equal("[global::System.TypedAttribute<int>]\n", Render(new DeclaredAttribute(type, [], [])));
    }

    private static ClassType Type(string name)
    {
        return new ClassType(name, "System", null, null, null) { Assembly = Source };
    }

    private static string Render(params DeclaredAttribute[] attributes)
    {
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        AttributeEmitter.EmitLines(attributes, writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString().ReplaceLineEndings("\n");
    }
}