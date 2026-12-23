using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

public sealed class OperatorChainTests
{
    private static readonly MistAssembly Source = new("Probe", MistAssemblyKind.Self);
    private readonly HandBuiltModel built = new();
    private readonly Dictionary<string, IMistType> types;

    public OperatorChainTests()
    {
        var (integer, text) = (built.Type("Int32"), built.Type("String"));
        var word = Newtype("Word", text);
        var plain = Enum("Plain", integer);
        var day = Enum("Day", integer);
        day.Assembly = new MistAssembly("Probe", MistAssemblyKind.Ambient);
        var days = Enum("Days", day);
        var contract = new AbstractType("IHas", "Probe", null, null, null) { Assembly = Source };
        var point = HandBuiltModel.Class("Pt");
        point.Assembly = Source;
        point.BaseAbstractTypes.Add(contract);
        var box = new ClassType("Box<>", "Probe", new Scope(null), null, null) { Assembly = Source };
        box.TypeParametersList.Add(new TypeParameter("T", 0, box.Scope, box));
        types = new Dictionary<string, IMistType>
        {
            ["int"] = integer,
            ["long"] = built.Type("Int64"),
            ["string"] = text,
            ["string?"] = built.Interner.GetOrCreateUnionType([text, built.Type("Void")]),
            ["int?"] = built.Interner.GetOrCreateUnionType([integer, built.Type("Void")]),
            ["int|string"] = built.Interner.GetOrCreateUnionType([integer, text]),
            ["Word"] = word,
            ["Plain"] = plain,
            ["Words"] = Enum("Words", word),
            ["Nested"] = Enum("Nested", plain),
            ["Mixed"] = Enum("Mixed", built.Interner.GetOrCreateUnionType([integer, text])),
            ["Day"] = day,
            ["Days"] = days,
            ["MoreDays"] = Enum("MoreDays", days),
            ["IHas"] = contract,
            ["IHas?"] = built.Interner.GetOrCreateUnionType([contract, built.Type("Void")]),
            ["Pt"] = point,
            ["Points"] = Enum("Points", point),
            ["Box.Days"] = Nested(box, "Days", day),
            ["Box.Points"] = Nested(box, "Points", point),
            ["unknown"] = UnknownType.Instance,
        };
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("Words", "string", "Word")]
    [InlineData("Words", "string?", "Word")]
    [InlineData("Words", "int|string", "Word,String")]
    [InlineData("Nested", "int", "Plain")]
    [InlineData("Nested", "long", "Plain")]
    [InlineData("Nested", "int|string", "Plain,Int32")]
    [InlineData("Plain", "int|string", "Int32")]
    [InlineData("Words", "Word", "")]
    [InlineData("Words", "Words", "")]
    [InlineData("Words", "unknown", "")]
    [InlineData("Plain", "int", "")]
    [InlineData("Plain", "long", "")]
    [InlineData("Mixed", "int|string", "")]
    [InlineData("Plain", "string", "")]
    [InlineData("Word", "string", "")]
    [InlineData("Points", "IHas", "Pt")]
    [InlineData("Points", "IHas?", "Pt")]
    [InlineData("Points", "Pt", "")]
    [InlineData("Pt", "IHas", "")]
    [InlineData("Days", "int", "Day,Int32")]
    [InlineData("Days", "int?", "Day,Int32")]
    [InlineData("Days", "long", "Day,Int32")]
    [InlineData("Days", "int|string", "Day,Int32")]
    [InlineData("Days", "Day", "")]
    [InlineData("MoreDays", "int", "Days,Day,Int32")]
    [InlineData("MoreDays", "Day", "Days")]
    [InlineData("Day", "int", "")]
    [InlineData("Day", "int|string", "Int32")]
    [InlineData("Box.Days", "int", "Day,Int32")]
    [InlineData("Box.Points", "IHas", "Pt")]
    public void OnlyAChainOfOperatorsIsWrittenOutAndItsLastStepIsLeftToTheTarget(string from, string to, string steps)
    {
        Assert.Equal(steps, string.Join(",", OperatorChains.Steps(types[from], types[to]).Select(step => step.Name)));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(false, "Box")]
    [InlineData(true, "Boxes,Box")]
    public void AnAbstractClosedOverUnknownIsEnteredFromTheClass(bool nested, string steps)
    {
        var slots = new HandBuiltSlots();
        var contract = (AbstractType)HandBuiltSlots.Generic(new AbstractType("IBox<>", "Probe", new Scope(null), null, null), "N", slots.Int);
        var box = HandBuiltModel.Class("Box");
        box.BaseAbstractTypes.Add(slots.Closed(contract, slots.Literal(3)));
        var boxes = Enum("Boxes", box);

        Assert.Equal(steps, string.Join(",", OperatorChains.Steps(
            nested ? Enum("MoreBoxes", boxes) : boxes, slots.Closed(contract, new UnknownValueType(slots.Int))).Select(step => step.Name)));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("Words", "string", "((string)((Probe.Word)(value)))")]
    [InlineData("Nested", "int", "((int)((Probe.Plain)(value)))")]
    [InlineData("Plain", "int", "((int)(value))")]
    [InlineData("Points", "IHas", "((Probe.IHas)((Probe.Pt)(value)))")]
    [InlineData("Days", "int", "((int)((int)((Probe.Day)(value))))")]
    public void ACastWritesEachStep(string from, string to, string expected)
    {
        Assert.Equal(expected, Render(new CastExpression(HandBuiltModel.Node(), Value(from), types[to], [], types[to])));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("Words", "string", "string slot = ((Probe.Word)value);")]
    [InlineData("Points", "IHas", "Probe.IHas slot = ((Probe.Pt)value);")]
    [InlineData("Points", "Pt", "Probe.Pt slot = value;")]
    [InlineData("Days", "long", "long slot = ((int)(Probe.Day)value);")]
    [InlineData("Days", "Day", "Probe.Day slot = value;")]
    public void ASlotTakesAValueThroughEachStep(string from, string slot, string expected)
    {
        Assert.Contains(expected, Emit(new LocalDeclarationStatement(new LocalVariable("slot", types[slot]), Value(from))), StringComparison.Ordinal);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("Words", "string", "((string)((Probe.Word)value))")]
    [InlineData("Nested", "int", "((int)((Probe.Plain)value))")]
    [InlineData("Nested", "long", "((long)((Probe.Plain)value))")]
    [InlineData("Plain", "int", "value")]
    [InlineData("Words", "Word", "value")]
    [InlineData("Days", "int", "((int)((int)(Probe.Day)value))")]
    [InlineData("Day", "int", "value")]
    public void AnOperandReachesTheOperatorsParameterThroughEachStep(string from, string parameter, string expected)
    {
        var binary = new BinaryExpression(HandBuiltModel.Node(), Value(from), BinaryOperatorKind.LessThan, Value(from), built.Type("Boolean"))
        {
            ParameterTypes = [types[parameter], types[parameter]],
        };

        Assert.Equal($"{expected} < {expected}", Render(binary));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("string?", "Words", "string", "held ?? ((Probe.Word)value)")]
    [InlineData("int?", "Nested", "int", "held ?? ((Probe.Plain)value)")]
    [InlineData("int?", "Plain", "int", "held ?? value")]
    [InlineData("int?", "Days", "int", "held ?? ((int)(Probe.Day)value)")]
    public void AFallbackReachesTheOptionalsValueThroughEachStep(string left, string right, string type, string expected)
    {
        var held = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("held", types[left]));

        Assert.Equal(expected, Render(new CoalesceExpression(HandBuiltModel.Node(), held, Value(right), types[type])));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AnOperandReachesADeclaredOperatorsParameterThroughEachStep()
    {
        var owner = HandBuiltModel.Struct("V");
        var declared = new Operator(OperatorKind.Plus, owner, [new Parameter("a", owner), new Parameter("b", types["int"])], new MemberModifiers { IsStatic = true }) { DeclaringType = owner };
        var left = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("left", owner));

        Assert.Equal("left + ((int)((Probe.Plain)value))", Render(
            new BinaryExpression(HandBuiltModel.Node(), left, BinaryOperatorKind.Add, Value("Nested"), owner) { Operator = declared, ParameterTypes = [owner, types["int"]] }));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("Words")]
    [InlineData("Plain")]
    public void TextIsJoinedWithTheEnumItself(string from)
    {
        var text = types["string"];
        var joins = new Operator(OperatorKind.Plus, text, [new Parameter("a", text), new Parameter("b", text)], new MemberModifiers { IsStatic = true, IsIntrinsic = true });
        var left = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("text", text));

        Assert.Equal("text + value", Render(
            new BinaryExpression(HandBuiltModel.Node(), left, BinaryOperatorKind.Add, Value(from), text) { Operator = joins, ParameterTypes = [text, text] }));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("Words", "string", "foreach (Probe.Words __e1 in values)", "string each = ((Probe.Word)__e1);")]
    [InlineData("Nested", "long", "foreach (Probe.Nested __e1 in values)", "long each = ((Probe.Plain)__e1);")]
    [InlineData("Plain", "int", "foreach (int each in values)", "")]
    public void ALoopVariableTakesAnElementThroughEachStep(string element, string variable, string header, string binding)
    {
        var values = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("values", SizedSequenceTypes.ArrayOf(types[element], null)));

        var emitted = Emit(new ForEachStatement(new LocalVariable("each", types[variable]), values, HandBuiltModel.Block()));

        Assert.Contains(header, emitted, StringComparison.Ordinal);
        Assert.Contains(binding, emitted, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ADeconstructedElementReachesItsTargetThroughEachStep()
    {
        var pair = new LocalReferenceExpression(
            HandBuiltModel.Node(), new LocalVariable("pair", built.Interner.GetOrCreateTupleType([types["Words"], types["Plain"]])));

        var emitted = Emit(new TupleDeconstructionStatement([new LocalVariable("text", types["string"]), new LocalVariable("number", types["int"])], pair));

        Assert.Contains("string text = ((Probe.Word)__tuple0.Item1);", emitted, StringComparison.Ordinal);
        Assert.Contains("int number = __tuple0.Item2;", emitted, StringComparison.Ordinal);
    }

    private LocalReferenceExpression Value(string type)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("value", types[type]));
    }

    private static string Emit(Statement statement)
    {
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        BodyEmitter.ResetTemporaries();
        BodyEmitter.EmitBlock(HandBuiltModel.Block(statement), [], writer, diagnostics);
        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString();
    }

    private static string Render(Expression expression)
    {
        var diagnostics = new DiagnosticBag();
        var rendered = BodyEmitter.Render(expression, diagnostics);
        Assert.Empty(diagnostics.ToImmutableArray());
        return rendered;
    }

    private static ClassType Newtype(string name, ConcreteType source)
    {
        var type = HandBuiltModel.Class(name);
        type.Assembly = Source;
        type.CloneSource = source;
        type.CloneSourceType = source;
        type.CastOperatorsList.Add(new CastOperator(source, new Parameter("value", type), true, new MemberModifiers { IsStatic = true })
        {
            DeclaringType = type,
            CopiesClone = true,
        });
        return type;
    }

    private ConstructedType Nested(ClassType box, string name, IMistType underlying)
    {
        var level = new EnumType(name, "Probe", null, box, null) { UnderlyingType = underlying, Assembly = Source };
        return built.Interner.GetOrCreateConstructedType(level, [], built.Interner.GetOrCreateConstructedType(box, [built.Type("Int32")]));
    }

    private static EnumType Enum(string name, IMistType underlying)
    {
        var type = HandBuiltModel.Enum(name, underlying);
        type.Assembly = Source;
        return type;
    }
}