using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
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
            new DeclaredAttribute(HandBuiltModel.Node(), Type("MarkAttribute"), [], []),
            new DeclaredAttribute(HandBuiltModel.Node(), Type("ProxyAttribute"), [], [])));
    }

    [Fact]
    public void ParameterAttributesAreEmittedInline()
    {
        var parameter = new Parameter("given", model.Type("Int32"));
        parameter.DeclaredAttributesList.Add(new DeclaredAttribute(HandBuiltModel.Node(), Type("MarkAttribute"), [], []));

        Assert.Equal("[System.MarkAttribute] int given", ParameterEmitter.Emit([parameter], new DiagnosticBag()));
    }

    [Fact]
    public void AnExtensionMethodsAttributesAreEmittedOnItsCarrierMethod()
    {
        var block = Extensions();
        var method = new Method("Twice", model.Type("Int32"), [], new MemberModifiers { Accessibility = Accessibility.Public }) { DeclaringBlock = block, Body = HandBuiltModel.Block() };
        block.MethodsList.Add(method);
        method.DeclaredAttributesList.Add(new DeclaredAttribute(HandBuiltModel.Node(), Type("MarkAttribute"), [], []));

        var (emitted, refusals) = Emit(block);

        Assert.Empty(refusals.ToImmutableArray());
        var lines = emitted.Split('\n').Select(line => line.Trim()).ToList();
        Assert.Equal("public static int Twice(this int self)", lines[lines.IndexOf("[System.MarkAttribute]") + 1]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DotNetFlagsOnAnExtensionMemberIsRefused(bool onProperty)
    {
        var block = Extensions();
        var method = new Method("Twice", model.Type("Int32"), [], default) { DeclaringBlock = block, Body = HandBuiltModel.Block() };
        var property = new Property("Half", model.Type("Int32"), default) { DeclaringBlock = block, Getter = new PropertyAccessor { Body = HandBuiltModel.Block() } };
        block.MethodsList.Add(method);
        block.PropertiesList.Add(property);
        (onProperty ? property.DeclaredAttributesList : method.DeclaredAttributesList).Add(Flags(MistAssemblyKind.Ambient, offset: 13));

        var (_, refusals) = Emit(block);

        AssertRefused(refusals, "This declaration cannot be a flags enum. '[Flags]' applies to .NET enums only.", 13);
    }

    [Fact]
    public void PositionalArgumentsKeepTheirOrderBeforeNamedArguments()
    {
        var integer = model.Type("Int32");
        var attribute = new DeclaredAttribute(HandBuiltModel.Node(), Type("RangeAttribute"),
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
        var attribute = new DeclaredAttribute(HandBuiltModel.Node(), Type("UsageAttribute"),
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

        Assert.Equal($"[System.ProxyAttribute(typeof({expected}))]\n", Render(new DeclaredAttribute(HandBuiltModel.Node(), Type("ProxyAttribute"), [argument], [])));
    }

    [Fact]
    public void AGenericAttributeKeepsItsTypeArgument()
    {
        var type = new ConstructedType(Type("TypedAttribute<>"), [model.Type("Int32")]);

        Assert.Equal("[System.TypedAttribute<int>]\n", Render(new DeclaredAttribute(HandBuiltModel.Node(), type, [], [])));
    }

    [Fact]
    public void DotNetFlagsOnAMistEnumIsRefusedAtTheAttribute()
    {
        var access = HandBuiltModel.Enum("Access", model.Type("Int32"));
        access.DeclaredAttributesList.Add(Flags(MistAssemblyKind.Ambient, offset: 7));
        var diagnostics = new DiagnosticBag();

        EnumEmitter.Emit(access, new CSharpWriter(), diagnostics);

        AssertRefused(diagnostics, "A Mist enum cannot be a flags enum. '[Flags]' applies to .NET enums only.", 7);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DotNetFlagsOnAnotherDeclarationIsRefusedOnceHoweverOftenItIsRendered(bool inline)
    {
        var attribute = Flags(MistAssemblyKind.Ambient, offset: 11);
        var diagnostics = new DiagnosticBag();

        for(var copy = 0; copy < 2; copy++)
        {
            if(inline)
            {
                _ = AttributeEmitter.Inline([attribute], diagnostics);
            }
            else
            {
                AttributeEmitter.EmitLines([attribute], new CSharpWriter(), diagnostics);
            }
        }

        AssertRefused(diagnostics, "This declaration cannot be a flags enum. '[Flags]' applies to .NET enums only.", 11);
    }

    [Fact]
    public void AProgramsOwnFlagsAttributeIsEmittedOnAnEnum()
    {
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        AttributeEmitter.EmitLines([Flags(MistAssemblyKind.Self)], writer, diagnostics, onEnum: true);

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Equal("[System.FlagsAttribute]\n", writer.ToString().ReplaceLineEndings("\n"));
    }

    private ExtensionBlock Extensions()
    {
        return new ExtensionBlock("self", "Probe", new Scope(null), null) { ResolvedReceiverType = model.Type("Int32"), CarrierName = "IntExtensions" };
    }

    private static (string Emitted, DiagnosticBag Refusals) Emit(ExtensionBlock block)
    {
        var writer = new CSharpWriter();
        var refusals = new DiagnosticBag();
        var anyEmitted = false;
        ExtensionBlockEmitter.Emit(block, writer, refusals, ref anyEmitted);
        return (writer.ToString().ReplaceLineEndings("\n"), refusals);
    }

    private static DeclaredAttribute Flags(MistAssemblyKind kind, int offset = 0)
    {
        var type = new ClassType("FlagsAttribute", "System", null, null, null) { Assembly = new MistAssembly("Declaring", kind) };
        return new DeclaredAttribute(HandBuiltModel.Node(offset), type, [], []);
    }

    private static void AssertRefused(DiagnosticBag diagnostics, string message, int offset)
    {
        var refusal = Assert.Single(diagnostics.ToImmutableArray());
        Assert.Equal("MIST0702", refusal.Number.Value);
        Assert.Equal(message, refusal.Message);
        Assert.Equal(offset, Assert.IsType<SourceRange>(refusal.Location).Offset);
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