using Mist.Common.Diagnostics;
using Mist.Common.Source;
using Mist.Generated;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class StampableStorageTests
{
    private readonly HandBuiltModel built = new();
    private readonly StructType integer = new("Int32", "Standard", null, null, null) { Modifiers = new MemberModifiers { IsIntrinsic = true } };

    [Theory]
    [InlineData("new", "func", "reference type")]
    [InlineData("stackalloc", "func", "reference type")]
    [InlineData("new", "Callback", "reference type")]
    [InlineData("stackalloc", "Callback", "reference type")]
    [InlineData("new", "Owner", "reference type")]
    [InlineData("stackalloc", "Owner", "reference type")]
    [InlineData("new", "NonStampable", "field 'value'")]
    [InlineData("stackalloc", "NonStampable", "field 'value'")]
    [InlineData("new", "RefPoint", "ref struct")]
    [InlineData("stackalloc", "RefPoint", "ref struct")]
    [InlineData("new", "Derived", "field 'owner'")]
    [InlineData("stackalloc", "Derived", "field 'owner'")]
    [InlineData("new", "int", null)]
    [InlineData("stackalloc", "int", null)]
    [InlineData("new", "string", "Item")]
    [InlineData("stackalloc", "string", "Item")]
    [InlineData("new", "open", "Item")]
    [InlineData("stackalloc", "open", "Item")]
    [InlineData("new", "struct", "Item")]
    [InlineData("stackalloc", "struct", "Item")]
    [InlineData("new", "stampable", null)]
    [InlineData("stackalloc", "stampable", null)]
    public void BareAllocationsRequireStampableStorage(string kind, string shape, string? reason)
    {
        var element = Element(shape);
        var node = HandBuiltModel.Node(17);
        var size = HandBuiltModel.Literal(integer, 2);
        var container = new ConstructedType(built.Type(kind == "new" ? "Array<,>" : "Span<,>"), [element, new LiftedType(integer, 2L)]);
        Expression allocation = kind == "new" ? new ArrayCreationExpression(node, element, size, container)
            : new StackallocExpression(node, element, size, container);

        var findings = built.Analyze(new StampabilityAnalyzer(), allocation);

        if(reason is null)
        {
            Assert.Null(Stampability.WhyNotStampable(element));
            Assert.Empty(findings);
            return;
        }

        Assert.Contains(reason, Stampability.WhyNotStampable(element), StringComparison.Ordinal);
        var error = Assert.Single(findings);
        Assert.Equal(DiagnosticSeverity.Error, error.Severity);
        Assert.Equal(kind == "new" ? "MIST0225" : "MIST0226", error.Number.Value);
        Assert.Equal(DiagnosticHelper.ResolveLocation(node).Location, error.Location);
        Assert.Contains(reason, error.Message, StringComparison.Ordinal);
        if(element is FunctionType)
        {
            Assert.Contains("func<", error.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void RefStructTypeArgumentsAreRefusedAtTheClosing()
    {
        var pair = HandBuiltModel.Struct("Pair<>");
        pair.TypeParametersList.Add(new TypeParameter("T", 0, pair.Scope, pair));
        var argument = Element("RefPoint");
        const string written = "          Pair<RefPoint>";
        var node = ParsedSyntax.Parse(written, MistParser.WithPositions.ParseElementTypeRef);
        node.Origin = new ParsedOrigin(new SourceText("hand-built.mist", written));
        built.Model.ConstructorConstraintClosures.RecordType(pair, [argument], node);

        var error = Assert.Single(built.Analyze(new RefStructPositionAnalyzer()));

        Assert.Equal(DiagnosticSeverity.Error, error.Severity);
        Assert.Equal("MIST0244", error.Number.Value);
        Assert.Equal(DiagnosticHelper.ResolveLocation(node).Location, error.Location);
        Assert.Contains("RefPoint", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("string", false)]
    [InlineData("open", false)]
    [InlineData("struct", false)]
    [InlineData("inherited", false)]
    [InlineData("auto string", false)]
    [InlineData("backed", false)]
    [InlineData("int", true)]
    [InlineData("stampable", true)]
    [InlineData("unused", true)]
    [InlineData("static", true)]
    [InlineData("auto int", true)]
    [InlineData("computed", true)]
    [InlineData("inherited int", true)]
    [InlineData("unmarked", true)]
    public void MarkedStructsMustProveInstanceStorage(string storage, bool accepted)
    {
        var generic = storage is "open" or "struct" or "stampable" or "unused" or "unmarked";
        var modifier = storage == "unmarked" ? "" : "stampable ";
        var name = generic ? "Value<T>" : "Value";
        var written = $"          {modifier}struct {name} {{ }}";
        var node = ParsedSyntax.Parse(written, MistParser.WithPositions.ParseTypeDeclaration);
        node.Origin = new ParsedOrigin(new SourceText("hand-built.mist", written));
        var type = new StructType(generic ? "Value<>" : "Value", "Probe", null, null, node)
        {
            Modifiers = new MemberModifiers { IsStampable = storage != "unmarked" },
        };
        var parameter = generic ? Parameter(type, storage) : null;
        var text = built.Type("String");
        switch(storage)
        {
            case "inherited":
                var parent = HandBuiltModel.Struct("Parent");
                Field(parent, "Item", text);
                type.BaseType = parent;
                break;
            case "inherited int":
                type.BaseType = Box("Parent<>", "Item", integer);
                break;
            case "auto int":
            case "auto string":
            case "backed":
                var auto = storage != "backed";
                type.PropertiesList.Add(new Property("Item", storage == "auto int" ? integer : text, new MemberModifiers())
                {
                    Getter = new PropertyAccessor { IsAuto = auto, Body = auto ? null : HandBuiltModel.Block() },
                    Setter = new PropertyAccessor { IsAuto = auto, Body = auto ? null : HandBuiltModel.Block() },
                    UsesBackingField = !auto,
                });
                break;
            case "static":
                Field(type, "Shared", text, isStatic: true);
                Field(type, "Item", integer);
                break;
            case "computed":
                type.PropertiesList.Add(new Property("Description", text, new MemberModifiers()) { Getter = new PropertyAccessor { Body = HandBuiltModel.Block() } });
                Field(type, "Item", integer);
                break;
            default:
                Field(type, "Item", storage == "string" ? text : storage is "int" or "unused" ? integer : parameter!);
                break;
        }

        var findings = built.Analyze(new StampabilityAnalyzer(), types: [type]);

        if(accepted)
        {
            Assert.Empty(findings);
            return;
        }

        var error = Assert.Single(findings);
        Assert.Equal(DiagnosticSeverity.Error, error.Severity);
        Assert.Equal("MIST0224", error.Number.Value);
        Assert.Equal(DiagnosticHelper.ResolveLocation(node).Location, error.Location);
        Assert.Contains("Item", error.Message, StringComparison.Ordinal);
    }

    private IMistType Element(string shape)
    {
        var text = built.Type("String");
        switch(shape)
        {
            case "func": return built.Interner.GetOrCreateFunctionType([integer], integer);
            case "Callback": return built.Interner.GetOrCreateFunctionType([], built.Type("Void"));
            case "Owner": return HandBuiltModel.Class("Owner");
            case "NonStampable": return Box("NonStampable<>", "value", text);
            case "RefPoint": return new StructType("RefPoint", "Ns", null, null, null) { Modifiers = new MemberModifiers { IsRef = true } };
            case "Derived":
                var parent = HandBuiltModel.Struct("Ancestor");
                Field(parent, "owner", text);
                return new StructType("Derived", "Probe", null, null, null) { BaseType = parent };
            case "int": return Box("Box<>", "Item", integer);
            case "string": return Box("Box<>", "Item", text);
            default: return Box("Box<>", "Item", Parameter(null, shape));
        }
    }

    private static TypeParameter Parameter(StructType? owner, string guarantee)
    {
        var parameter = new TypeParameter("T", 0, owner?.Scope ?? new(null), owner);
        owner?.TypeParametersList.Add(parameter);
        if(guarantee is "struct" or "stampable")
        {
            parameter.ConstraintsList.Add(new KeywordConstraint(guarantee == "struct" ? TypeParameterConstraintKind.Struct : TypeParameterConstraintKind.Stampable));
        }

        return parameter;
    }

    private static ConstructedType Box(string name, string field, IMistType argument)
    {
        var box = HandBuiltModel.Struct(name);
        Field(box, field, Parameter(box, "open"));
        return new ConstructedType(box, [argument]);
    }

    private static void Field(StructType type, string name, IMistType item, bool isStatic = false)
    {
        type.FieldsList.Add(new Field(name, item, default, new MemberModifiers { IsStatic = isStatic }) { DeclaringType = type });
    }
}