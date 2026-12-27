using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class SpelledUnionEntryTests
{
    private readonly HandBuiltRefinements h = new();
    private readonly SlotRefinements refinements = new();
    private readonly IMistType small;
    private readonly UnionType smallOrByte;

    public SpelledUnionEntryTests()
    {
        small = h.Refine(h.Int, ComparisonKind.LessThan, 10L, "Small");
        smallOrByte = new UnionType([small, h.Built.Type("Byte")]);
    }

    [Fact]
    public void AValueIsCastToTheConstituentAnalysisNamed()
    {
        var value = h.Literal(200);
        refinements.Enter(value, h.Built.Type("Byte"), smallOrByte);

        Assert.Equal("((byte)200)", Entering(value, smallOrByte));
        Assert.Equal("200", Entering(h.Literal(200), smallOrByte));
    }

    [Fact]
    public void AConstituentSharingItsSpellingIsEnteredThroughItsFactory()
    {
        var value = h.Literal(3000);
        var union = new UnionType([small, h.Int]);
        refinements.Enter(value, h.Int, union);

        Assert.Equal($"{UnionCarrierNames.CarrierName(union)}.{UnionCarrierNames.EntryFactory(h.Int, union)}(3000)", Entering(value, union));
    }

    [Fact]
    public void AnArmItsFactoryAlreadyMakesTheCarrierIsNotCastToIt()
    {
        var taken = h.Literal("nope");
        var union = new UnionType([h.Regex("[A-Z][1-9]", "Seat"), h.String]);
        refinements.Enter(taken, h.String, union);
        var choice = new SwitchExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(h.Int, "n"),
            [new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), h.Int, null), null, taken)], union);

        Assert.Equal(
            $"n switch {{ var _ => {UnionCarrierNames.CarrierName(union)}.{UnionCarrierNames.EntryFactory(h.String, union)}(\"nope\") }}", Entering(choice, union));
    }

    [Fact]
    public void AnArmEntersTheCarrierBeforeTheArmsShareAType()
    {
        var taken = h.Literal(200);
        refinements.Enter(taken, h.Built.Type("Byte"), smallOrByte);
        var choice = new SwitchExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(h.Int, "n"),
        [
            new SwitchArm(HandBuiltModel.Node(), h.Compare(h.Int, ComparisonKind.Equal, 1), null, taken),
            new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), h.Int, null), null, HandBuiltRefinements.Local(small, "s")),
        ], smallOrByte);

        Assert.Equal("n switch { 1 => ((Union_Byte_Int32)(((byte)200))), var _ => s }", Entering(choice, smallOrByte));
    }

    [Fact]
    public void ATupleArmWithACastElementEntersItsSlotBeforeTheArmsShareAType()
    {
        var target = Tuple(smallOrByte, h.Int);
        var taken = h.Literal(200);
        refinements.Enter(taken, h.Built.Type("Byte"), smallOrByte);
        var choice = new SwitchExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(h.Int, "n"),
        [
            new SwitchArm(HandBuiltModel.Node(), h.Compare(h.Int, ComparisonKind.Equal, 1), null, Written(taken)),
            new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), h.Int, null), null, Written(HandBuiltRefinements.Local(small, "s"))),
        ], target);

        Assert.Equal("n switch { 1 => (((Union_Byte_Int32, int))((((byte)200), 1))), var _ => (s, 1) }", Entering(choice, target));
    }

    [Fact]
    public void ACompoundAssignmentsTargetIsReadAsItsConstituentAndWrittenAsItself()
    {
        var added = new Operator(OperatorKind.Plus, h.Int, [new Parameter("l", smallOrByte), new Parameter("r", h.String)], new MemberModifiers { IsStatic = true });
        var compound = new CompoundAssignmentExpression(
            HandBuiltModel.Node(), HandBuiltRefinements.Local(h.Int, "x"), BinaryOperatorKind.Add, HandBuiltRefinements.Local(h.String, "r"), h.Int, added, IncrementForm.None)
        { ParameterTypes = [smallOrByte, h.String] };
        var graphs = new FlowGraphs();
        using var entered = EmissionFlow.Enter(graphs);
        refinements.Enter(graphs.Compounds.LongForm(compound).Value, h.Built.Type("Byte"), smallOrByte);

        Assert.Equal("x = ((byte)x) + (r)", Entering(compound, null));
    }

    [Fact]
    public void AnOptionalsPresentValueIsCastToTheConstituentAnalysisNamed()
    {
        var missing = h.Built.Type("Void");
        var union = new UnionType([small, h.Built.Type("Byte"), missing]);
        var optional = HandBuiltRefinements.Local(new UnionType([h.Int, missing]), "q");
        var cast = new CastExpression(HandBuiltModel.Node(), optional, union, [], union);
        refinements.EnterPresent(optional, h.Built.Type("Byte"), union);

        Assert.Matches(@"^\(q is \{ \} (\w+) \? \(\(Union_Byte_Int32_Void\)\(\(\(byte\)\1\)\)\) : \S+\.Instance\)$", Entering(optional, union));
        foreach(var converted in new Expression[] { cast, new AsExpression(HandBuiltModel.Node(), optional, union, AsConversionKind.Widening, null, union) })
        {
            Assert.Matches(@"^\(\(Union_Byte_Int32_Void\)\(\(q is \{ \} (\w+) \? \(\(Union_Byte_Int32_Void\)\(\(\(byte\)\1\)\)\) : \S+\.Instance\)\)\)$", Entering(converted, null));
        }
    }

    [Fact]
    public void AnOptionalConvertedToAUnionOfNoRefinementEntersAsItsPresentValueOrAsVoid()
    {
        var missing = h.Built.Type("Void");
        var union = Union(h.String, h.Built.Type("Int64"), missing);
        var optional = HandBuiltRefinements.Local(Union(h.Int, missing), "q");
        var converted = new AsExpression(HandBuiltModel.Node(), optional, union, AsConversionKind.Widening, null, union);
        var cast = new CastExpression(HandBuiltModel.Node(), optional, union, [], union);

        foreach(var value in new Expression[] { converted, cast })
        {
            Assert.Matches(@"^\(\((\w+)\)\(\(q is \{ \} (\w+) \? \(\1\)\(\2\) : \S+\.Instance\)\)\)$", Entering(value, null));
        }
    }

    [Fact]
    public void AnOptionalElementIsReadAsItsPresentValueOrAsVoid()
    {
        var missing = h.Built.Type("Void");
        var optional = new UnionType([h.Int, missing]);
        var array = new ConstructedType(h.Built.Type("Array<,>"), [optional, h.Built.Type("Unknown")]);
        var each = new LocalVariable("each", Union(small, h.Built.Type("Int64"), missing));
        var loop = new ForEachStatement(each, HandBuiltRefinements.Local(array, "items"), HandBuiltModel.Block());
        var parts = new TupleDeconstructionStatement([each, new LocalVariable("n", h.Int)], HandBuiltRefinements.Local(Tuple(optional, h.Int), "pair")) { HasExplicitTypes = true };

        Assert.Matches(@"foreach \(int\? (\w+) in items\)\s+\{\s+Union_Int32_Int64_Void each = \(\1 is \{ \} (\w+) \? \(Union_Int32_Int64_Void\)\(\(long\)\2\) : .+\.Instance\)+;", Emitted(loop));
        Assert.Matches(@"Union_Int32_Int64_Void each = \(\w+\.Item1 is \{ \} (\w+) \? \(Union_Int32_Int64_Void\)\(\(long\)\1\) : .+\.Instance\)+;", Emitted(parts));
    }

    [Fact]
    public void ATupleIsCastToTheOneItHoldsWhereCSharpWouldSelectAnUnprovenOne()
    {
        var wide = h.Built.Type("Int64");
        var union = Union(Tuple(wide, wide), Tuple(wide, small), h.String);
        var value = HandBuiltRefinements.Local(Tuple(h.Int, h.Int), "t");
        var holding = HandBuiltRefinements.Local(Tuple(h.Int, small), "s");

        Assert.Equal("(((long, long))t)", Entering(value, union));
        Assert.Equal("s", Entering(holding, union));
        Assert.Matches(@"^\(\((\w+)\)\(\(\(\(long, long\)\)t\)\)\)$", Entering(new CastExpression(HandBuiltModel.Node(), value, union, [], union), null));
    }

    [Fact]
    public void ALiteralKeepsTheTupleItsElementIsProvenFor()
    {
        var wide = h.Built.Type("Int64");
        var union = Union(Tuple(wide, wide), Tuple(wide, small), h.String);
        var element = HandBuiltRefinements.Local(h.Int, "n");
        var value = new TupleLiteralExpression(HandBuiltModel.Node(), [h.Literal(1L), element], [null, null], Tuple(h.Int, h.Int));

        Assert.Equal("(((long, long))(1, n))", Entering(value, union));
        refinements.Prove(element, small, holds: true);
        Assert.Equal("(1, n)", Entering(value, union));
        refinements.Prove(element, small, holds: false);
        Assert.Equal("(((long, long))(1, n))", Entering(value, union));
    }

    [Fact]
    public void AnElementEntersAUnionInsideATupleUnproven()
    {
        var target = Tuple(Union(small, h.Built.Type("Int64")), Union(Tuple(h.Built.Type("Int64"), h.Int), Tuple(small, h.Int), h.String));
        var value = HandBuiltRefinements.Local(Tuple(h.Int, Tuple(h.Int, h.Int)), "t");

        Assert.Matches(
            @"^\(t is var (\w+) \? \(\(Union_Int32_Int64\)\(\(long\)\1\.Item1\), \(\w+\)\(\(\(long, int\)\)\1\.Item2\)\) : default\)$",
            Entering(value, target));
    }

    [Fact]
    public void AStoredElementEntersTheUnionHoldingItsRefinementBeforeArmsShareAType()
    {
        var value = HandBuiltRefinements.Local(Tuple(small, h.Int), "t");
        var target = Tuple(Union(small, h.Built.Type("Int64")), h.Int);

        Assert.Matches(@"^\(t is var (\w+) \? \(\(Union_Int32_Int64\)\1\.Item1, \1\.Item2\) : default\)$", Entering(value, target));
    }

    [Fact]
    public void AnOperandOfADeclaredOperatorEntersItsParameterAsAnArgumentDoes()
    {
        var parameter = Tuple(h.String, Union(small, h.Built.Type("Int64")));
        var (left, right) = (HandBuiltRefinements.Local(h.String, "l"), HandBuiltRefinements.Local(Tuple(h.String, h.Int), "t"));
        var added = new Operator(OperatorKind.Plus, h.String, [new Parameter("l", h.String), new Parameter("r", parameter)], new MemberModifiers { IsStatic = true });
        var binary = new BinaryExpression(HandBuiltModel.Node(), left, BinaryOperatorKind.Add, right, h.String) { Operator = added, ParameterTypes = [h.String, parameter] };
        var compound = new CompoundAssignmentExpression(HandBuiltModel.Node(), left, BinaryOperatorKind.Add, right, h.String, added, IncrementForm.None)
        { ParameterTypes = [h.String, parameter] };

        Assert.Matches(@"^l \+ \(t is var (\w+) \? \(\1\.Item1, \(Union_Int32_Int64\)\(\(long\)\1\.Item2\)\) : default\)$", Entering(binary, null));
        Assert.Matches(@"^l \+= \(t is var (\w+) \? \(\1\.Item1, \(Union_Int32_Int64\)\(\(long\)\1\.Item2\)\) : default\)$", Entering(compound, null));
    }

    [Fact]
    public void ACompoundAssignmentsTupleTargetEntersItsParameterAndIsWrittenAsItself()
    {
        var parameter = Tuple(h.String, Union(small, h.Built.Type("Int64")));
        var stored = Tuple(h.String, h.Int);
        var added = new Operator(OperatorKind.Plus, stored, [new Parameter("l", parameter), new Parameter("r", h.String)], new MemberModifiers { IsStatic = true });
        var compound = new CompoundAssignmentExpression(
            HandBuiltModel.Node(), HandBuiltRefinements.Local(stored, "x"), BinaryOperatorKind.Add, HandBuiltRefinements.Local(h.String, "r"), stored, added, IncrementForm.None)
        { ParameterTypes = [parameter, h.String] };

        Assert.Matches(@"^x = \(x is var (\w+) \? \(\1\.Item1, \(Union_Int32_Int64\)\(\(long\)\1\.Item2\)\) : default\) \+ \(r\)$", Entering(compound, null));
    }

    [Fact]
    public void AConversionsOperandEntersItsParameterAsAnArgumentDoes()
    {
        var missing = h.Built.Type("Void");
        var parameter = Tuple(h.String, Union(small, h.Built.Type("Int64")));
        var optionals = Union(small, h.Built.Type("Int64"), missing);
        var stored = HandBuiltRefinements.Local(Tuple(h.String, h.Int), "t");
        var optional = HandBuiltRefinements.Local(Union(h.Int, missing), "q");

        foreach(var converted in new Expression[] { Converted(stored, parameter), Cast(stored, parameter) })
        {
            Assert.Matches(@"\(t is var (\w+) \? \(\1\.Item1, \(Union_Int32_Int64\)\(\(long\)\1\.Item2\)\) : default\)\)+$", Entering(converted, null));
        }

        foreach(var converted in new Expression[] { Converted(optional, optionals), Cast(optional, optionals) })
        {
            Assert.Matches(@"\(q is \{ \} (\w+) \? \(Union_Int32_Int64_Void\)\(\(long\)\1\) : \S+\.Instance\)+$", Entering(converted, null));
        }
    }

    [Fact]
    public void AnElementReadIntoAConversionEntersItsParameter()
    {
        var parameter = Union(small, h.Built.Type("Int64"));
        var read = new ElementReadExpression(HandBuiltModel.Node(), h.Int);
        refinements.Enter(read, h.Built.Type("Int64"), parameter);
        var array = new ConstructedType(h.Built.Type("Array<,>"), [h.Int, h.Built.Type("Unknown")]);
        var loop = new ForEachStatement(
            new LocalVariable("each", h.String), HandBuiltRefinements.Local(array, "items"), HandBuiltModel.Block(), (ImplicitConversionExpression)Converted(read, parameter));
        var parts = new TupleDeconstructionStatement(
            [new LocalVariable("each", h.String), new LocalVariable("n", h.Int)], HandBuiltRefinements.Local(Tuple(h.Int, h.Int), "pair"),
            [(ImplicitConversionExpression)Converted(read, parameter), null])
        { HasExplicitTypes = true };

        Assert.Matches(@"string each = \(\(string\)\(\(Union_Int32_Int64\)\(\(\(long\)__element\d+\)\)\)\);", Emitted(loop));
        Assert.Matches(@"string each = \(\(string\)\(\(Union_Int32_Int64\)\(\(\(long\)__tuple\d+\.Item1\)\)\)\);", Emitted(parts));
    }

    private TupleLiteralExpression Written(Expression element)
    {
        return new TupleLiteralExpression(HandBuiltModel.Node(), [element, h.Literal(1)], [null, null], Tuple(element.Type, h.Int));
    }

    private CastOperator Declared(IMistType parameter)
    {
        return new CastOperator(h.String, new Parameter("r", parameter), isImplicit: true, new MemberModifiers { IsStatic = true });
    }

    private Expression Converted(Expression value, IMistType parameter)
    {
        return new ImplicitConversionExpression(HandBuiltModel.Node(), value, h.String, [new ConversionFunction(Declared(parameter), parameter, h.String)]);
    }

    private Expression Cast(Expression value, IMistType parameter)
    {
        return new CastExpression(HandBuiltModel.Node(), value, h.String, [new ConversionFunction(Declared(parameter), parameter, h.String)], h.String);
    }

    private ITupleType Tuple(params IMistType[] elements)
    {
        return h.Built.Interner.GetOrCreateTupleType(elements);
    }

    private static UnionType Union(params IMistType[] constituents)
    {
        return new UnionType(constituents);
    }

    private string Emitted(Statement statement)
    {
        using var entries = SlotPredicates.Enter(refinements);
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        BodyEmitter.EmitStatement(statement, writer, diagnostics);
        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString();
    }

    private string Entering(Expression value, IMistType? slot)
    {
        using var entries = SlotPredicates.Enter(refinements);
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        BodyEmitter.EmitEntering(value, slot, writer, diagnostics);
        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString();
    }
}