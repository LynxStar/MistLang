using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class VoidPatternEmissionTests
{
    private static readonly MistAssembly Standard = new(MistAssembly.StandardName, MistAssemblyKind.Standard);
    private readonly HandBuiltModel built = new();
    private readonly Storm.Runtime.SyntaxNode node = HandBuiltModel.Node();

    [Theory]
    [InlineData("Int32", false, "value is null")]
    [InlineData("Int32", true, "value is not null")]
    [InlineData("String", false, "value is null")]
    [InlineData("Point", false, "value is null")]
    [InlineData("Node", false, "value is null")]
    [InlineData("K", false, "value is null")]
    public void VoidTestedAgainstAnOptionalAsksWhetherTheValueIsAbsent(string type, bool negated, string expected)
    {
        IMistType payload = type switch
        {
            "Point" => HandBuiltModel.Struct("Point"),
            "Node" => HandBuiltModel.Class("Node"),
            "K" => new TypeParameter("K", 0, HandBuiltModel.Class("Slot<>").Scope, null),
            _ => built.Type(type),
        };
        var optional = new UnionType([payload, built.Type("Void")]);
        var absence = new TypeTestPattern(node, built.Type("Void"), binding: null) { TestsAbsence = true };
        Pattern pattern = negated ? new NegatedPattern(node, optional, absence) : absence;

        Assert.Equal(expected, Test(new LocalVariable("value", optional), pattern));
    }

    [Theory]
    [InlineData(false, "value is { IsVoid: true }")]
    [InlineData(true, "value is not ({ IsVoid: true })")]
    public void AnOptionalClosedOverAUnionTestsItsVoidTag(bool negated, string expected)
    {
        var nothing = built.Type("Void");
        var closed = new UnionType([built.Type("Int32"), built.Type("String"), nothing]);
        var absence = new TypeTestPattern(node, nothing, binding: null) { TestsAbsence = true };
        Pattern pattern = negated ? new NegatedPattern(node, closed, absence) : absence;

        Assert.Equal(expected, Test(new LocalVariable("value", closed), pattern));
    }

    [Fact]
    public void VoidInASwitchOverAnOptionalBecomesANullPattern()
    {
        var integer = built.Type("Int32");
        var nothing = built.Type("Void");
        var optional = new UnionType([integer, nothing]);
        var absent = new TypeTestPattern(node, nothing, binding: null) { TestsAbsence = true };
        var held = new LocalVariable("held", integer);
        var present = new TypeTestPattern(node, integer, held);
        var number = new LocalReferenceExpression(node, new LocalVariable("number", optional));
        var choice = new SwitchExpression(node, number,
            [new SwitchArm(node, absent, null, HandBuiltModel.Literal(integer, 0)), new SwitchArm(node, present, null, new LocalReferenceExpression(node, held))],
            integer);

        Assert.Contains("number switch { null => 0, int held => held }", Emit(choice));
    }

    [Fact]
    public void VoidInOptionalPropertyPatternsTestsAbsence()
    {
        var owner = HandBuiltModel.Class("Node");
        var nothing = built.Type("Void");
        var next = new UnionType([owner, nothing]);
        var weight = new UnionType([built.Type("Int32"), nothing]);
        var absent = new TypeTestPattern(node, nothing, binding: null) { TestsAbsence = true };
        var nextField = new Field("Next", next, OwnershipKind.Unrestricted, default) { DeclaringType = owner };
        var weightField = new Field("Weight", weight, OwnershipKind.Unrestricted, default) { DeclaringType = owner };
        var pattern = new PropertyPattern(node, owner,
            [
                new PropertySubpattern(node, "Next", absent, next, new FieldResult(nextField, owner, [])),
                new PropertySubpattern(node, "Weight", new NegatedPattern(node, weight, absent), weight, new FieldResult(weightField, owner, [])),
            ]);

        Assert.Equal("node is { Next: null, Weight: not null }", Test(new LocalVariable("node", owner), pattern));
    }

    [Theory]
    [InlineData(false, "Union_Int32_String_Void held = Standard.Void.Instance;")]
    [InlineData(true, "int? held = null;")]
    public void AVoidLiteralEntersACarrierAsUnitAndAnOptionalAsNull(bool optional, string expected)
    {
        var nothing = built.Type("Void");
        var integer = built.Type("Int32");
        var slot = optional ? new UnionType([integer, nothing]) : new UnionType([integer, built.Type("String"), nothing]);
        var value = new VoidLiteralExpression(node, optional ? VoidReading.Absence : VoidReading.Singleton, optional ? slot : nothing);
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        BodyEmitter.EmitStatement(new LocalDeclarationStatement(new LocalVariable("held", slot), value), writer, diagnostics);

        Assert.Equal(expected, writer.ToString().Trim());
        Assert.Empty(diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData(false, "MistArray.FromSource(4, source)")]
    [InlineData(true, "MistArray.FromSource(4, source, Standard.Void.Instance)")]
    public void RelocationSuppliesTheAbsentValueWhenANewSlotNeedsATag(bool tagged, string expected)
    {
        var nothing = built.Type("Void");
        nothing.Assembly = Standard;
        var element = tagged
            ? new UnionType([built.Type("Int32"), built.Type("String"), nothing])
            : new UnionType([built.Type("Int32"), nothing]);
        var array = built.Type("Array<,>");
        var small = new ConstructedType(array, [element, new LiftedType(built.Type("Int32"), 2)]);
        var large = new ConstructedType(array, [element, new LiftedType(built.Type("Int32"), 4)]);
        var source = new LocalReferenceExpression(node, new LocalVariable("source", small));
        var factory = new Method("FromSource", large, [], new MemberModifiers { IsStatic = true, IsIntrinsic = true }) { DeclaringType = array };
        var call = new InvocationExpression(node, HandBuiltModel.Literal(large), [source], large, factory, [small]);

        Assert.Equal(expected, Emit(call));
    }

    [Fact]
    public void AVoidPatternAgainstACarrierTestsItsTag()
    {
        var nothing = built.Type("Void");
        nothing.Assembly = Standard;
        var held = new LocalVariable("held", new UnionType([built.Type("Int32"), built.Type("String"), nothing]));

        Assert.Equal("held.AsVoidOrNull is Standard.Void", Test(held, new TypeTestPattern(node, nothing, binding: null, constituent: nothing)));
    }

    [Fact]
    public void VoidTestedAgainstAValueOfNoUnionFindsAnAbsentOptionalOrTheUnitValue()
    {
        var widened = new LocalVariable("widened", UnknownType.Instance);

        Assert.Equal("widened is (null or Standard.Void)",
            Test(widened, new TypeTestPattern(node, built.Type("Void"), binding: null)));
    }

    [Fact]
    public void VoidTestedAgainstAValueOfTypeVoidIsATypeTestAlone()
    {
        var nothing = built.Type("Void");
        nothing.Assembly = Standard;
        var integer = built.Type("Int32");
        var pair = new TupleType([nothing, integer]);
        var unit = new TypeTestPattern(node, nothing, binding: null);
        var three = new ComparisonPattern(node, integer, ComparisonKind.Equal, HandBuiltModel.Literal(integer, 3));

        Assert.Equal("y is (Standard.Void, 3)", Test(new LocalVariable("y", pair), new TuplePattern(node, [unit, three], pair, null, null)));
        Assert.Equal("u is Standard.Void", Test(new LocalVariable("u", nothing), unit));
    }

    private string Test(LocalVariable scrutinee, Pattern pattern)
    {
        return Emit(new IsPatternExpression(node, new LocalReferenceExpression(node, scrutinee), pattern, built.Type("Boolean")));
    }

    private static string Emit(Expression expression)
    {
        var diagnostics = new DiagnosticBag();
        var emitted = BodyEmitter.Render(expression, diagnostics);
        Assert.Empty(diagnostics.ToImmutableArray());
        return emitted;
    }
}