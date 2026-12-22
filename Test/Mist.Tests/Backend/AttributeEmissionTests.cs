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
public sealed class AttributeEmissionTests
{
    private static readonly MistAssembly Source = new("Probe", MistAssemblyKind.Self);
    private readonly HandBuiltModel model = new();

    [Fact]
    public void AttributesAreEmittedInOrderOnSeparateLines()
    {
        Assert.Equal("[System.MarkAttribute]\n[System.ProxyAttribute]\n", Render(
            new DeclaredAttribute(Type("MarkAttribute"), [], []),
            new DeclaredAttribute(Type("ProxyAttribute"), [], [])));
    }

    [Fact]
    public void ParameterAttributesAreEmittedInline()
    {
        var parameter = new Parameter("given", model.Type("Int32"));
        parameter.DeclaredAttributesList.Add(new DeclaredAttribute(Type("MarkAttribute"), [], []));

        Assert.Equal("[System.MarkAttribute] int given", ParameterEmitter.Emit([parameter], new DiagnosticBag()));
    }

    [Fact]
    public void PositionalArgumentsKeepTheirOrderBeforeNamedArguments()
    {
        var integer = model.Type("Int32");
        var attribute = new DeclaredAttribute(Type("RangeAttribute"),
            [HandBuiltModel.Literal(integer, 0), HandBuiltModel.Literal(integer, 100)],
            [("Label", HandBuiltModel.Literal(model.Type("String"), "x"))]);

        Assert.Equal("[System.RangeAttribute(0, 100, Label = \"x\")]\n", Render(attribute));
    }

    [Fact]
    public void AFlagsLiteralIsAConstantOfItsMembers()
    {
        var targets = HandBuiltModel.Enum("Targets", model.Type("Int32"));
        targets.IsFlags = true;
        targets.Assembly = new MistAssembly("Probe", MistAssemblyKind.Ambient);
        var (one, two) = (new EnumMember("One", false, null), new EnumMember("Two", false, null));
        targets.MembersList.AddRange([one, two]);
        var attribute = new DeclaredAttribute(Type("UsageAttribute"),
            [literal(member(one), literal(member(two), member(one)))],
            [("Also", literal())]);

        Assert.Equal("[System.UsageAttribute((Probe.Targets.One | (Probe.Targets.Two | Probe.Targets.One)), Also = (Probe.Targets)0)]\n", Render(attribute));

        FlagsLiteralExpression literal(params Expression[] elements)
        {
            return new(HandBuiltModel.Node(), elements, targets);
        }

        MemberAccessExpression member(EnumMember named)
        {
            return new(HandBuiltModel.Node(), new TypeReferenceExpression(HandBuiltModel.Node(), targets), named.Name, targets, member: new EnumMemberResult(named, targets));
        }
    }

    [Theory]
    [InlineData(false, "int")]
    [InlineData(true, "System.Box<int>")]
    public void ATypeArgumentBecomesTypeof(bool constructed, string expected)
    {
        var integer = model.Type("Int32");
        IMistType type = constructed ? new ConstructedType(Type("Box<>"), [integer]) : integer;
        var argument = new TypeLiteralExpression(HandBuiltModel.Node(), type, model.Type("Type"));

        Assert.Equal($"[System.ProxyAttribute(typeof({expected}))]\n", Render(new DeclaredAttribute(Type("ProxyAttribute"), [argument], [])));
    }

    [Fact]
    public void AGenericAttributeKeepsItsTypeArgument()
    {
        var type = new ConstructedType(Type("TypedAttribute<>"), [model.Type("Int32")]);

        Assert.Equal("[System.TypedAttribute<int>]\n", Render(new DeclaredAttribute(type, [], [])));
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