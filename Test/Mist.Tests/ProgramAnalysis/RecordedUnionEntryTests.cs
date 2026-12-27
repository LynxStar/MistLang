using System.Globalization;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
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

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class RecordedUnionEntryTests
{
    private readonly HandBuiltRefinements h = new();
    private readonly RefinedType small;
    private readonly RefinedType big;
    private readonly RefinedType bigPos;
    private readonly IMistType wide;

    public RecordedUnionEntryTests()
    {
        small = h.Refine(h.Int, ComparisonKind.LessThan, 5L, "Small");
        big = h.Refine(h.Int, ComparisonKind.GreaterThan, 10L, "Big");
        wide = h.Built.Type("Int64");
        bigPos = h.Refine(wide, ComparisonKind.GreaterThan, 0L, "BigPos");
    }

    [Theory]
    [InlineData(30L, "BigPos")]
    [InlineData(3L, null)]
    public void ADefaultEntryNamesTheRefinementItSatisfiesWhereCSharpWouldSelectAnother(long written, string? expected)
    {
        var value = h.Literal(written);
        var field = new Field("F", Union(bigPos, wide, small), default, new MemberModifiers());
        var root = new SourceRoot(value, null, MistAssembly.Synthetic, Member: null) { Initializes = field, DefaultOverridePath = ["F"] };

        Assert.Equal(expected, Entered(value, root));
    }

    [Theory]
    [InlineData("Big", "BigPos")]
    [InlineData("Small", null)]
    public void ADeconstructedElementNamesTheRefinementItsTypeSatisfiesWhereCSharpWouldSelectAnother(string element, string? expected)
    {
        var target = new LocalVariable("a", Union(bigPos, wide, small));
        var pair = h.Built.Interner.GetOrCreateTupleType([element == "Big" ? big : small, h.Int]);
        var statement = new TupleDeconstructionStatement([target, new LocalVariable("b", h.Int)], HandBuiltRefinements.Local(pair, "pair")) { HasExplicitTypes = true };

        Assert.Equal(expected, Entered(target, new SourceRoot(statement, null, MistAssembly.Synthetic, Member: null)));
    }

    [Theory]
    [InlineData("3000", "Small, Int64", null, "Int64")]
    [InlineData("3", "Small, Int64", null, null)]
    [InlineData("Int32", "Small, Int64", null, "Int64")]
    [InlineData("30", "BigPos, Int64, Small", null, "BigPos")]
    [InlineData("30", "Small, Int32", null, "Int32")]
    [InlineData("3000", "Small, Single, Decimal", "MIST0271", null)]
    public void AnOperandOfADeclaredOperatorIsProvenAsAnArgumentIs(string operand, string parameter, string? refused, string? expected)
    {
        var value = operand == "Int32" ? HandBuiltRefinements.Local(h.Int) : (Expression)h.Literal(long.Parse(operand, CultureInfo.InvariantCulture));

        Assert.Equal((refused, expected), Judged(value, Evaluated(Added(HandBuiltRefinements.Local(h.String, "l"), value, Union([.. parameter.Split(", ").Select(Named)])))));
    }

    [Fact]
    public void ACompoundAssignmentsTargetNamesItsConstituentApartFromTheLocationItWrites()
    {
        var target = HandBuiltRefinements.Local(h.Int, "x");
        var operation = Added(target, HandBuiltRefinements.Local(h.String, "r"), h.String, Union(small, wide));
        var compound = new CompoundAssignmentExpression(
            HandBuiltModel.Node(), target, BinaryOperatorKind.Add, operation.Right, h.Int, operation.Operator, IncrementForm.None)
        { ParameterTypes = operation.ParameterTypes };
        var root = Evaluated(compound);

        var graphs = new FlowGraphs();
        Assert.Equal((null, "Int64"), Judged(graphs.Compounds.LongForm(compound).Value, root, graphs));
        Assert.Equal((null, null), Judged(target, root));
    }

    [Theory]
    [InlineData("Int32", "Small, Int64, Void", null, "Int64")]
    [InlineData("Small", "Small, Int64, Void", null, null)]
    [InlineData("Int32", "String, Int64, Void", null, null)]
    [InlineData("Int32", "Small, Single, Decimal, Void", "MIST0272", null)]
    public void AnOptionalsPresentValueIsProvenAsTheValueItselfIs(string payload, string target, string? refused, string? expected)
    {
        var optional = HandBuiltRefinements.Local(Union(Named(payload), h.Built.Type("Void")), "q");
        var union = Union([.. target.Split(", ").Select(Named)]);
        var cast = new CastExpression(HandBuiltModel.Node(), optional, union, [], union);
        var literal = Written(optional, h.Literal(1L));

        foreach(var statement in new Statement[]
        {
            HandBuiltRefinements.Need(optional, union),
            HandBuiltRefinements.Evaluate(cast),
            HandBuiltRefinements.Evaluate(Widened(optional, union)),
            HandBuiltRefinements.Need(literal, Tuple(union, h.Int)),
        })
        {
            var (number, refinements) = Analyzed(new SourceRoot(statement, null, MistAssembly.Synthetic, Member: null));
            Assert.Equal((refused, expected), (number, refinements.PresentEnteredAs(optional)?.Constituent.Name));
        }
    }

    [Theory]
    [InlineData(30L, false)]
    [InlineData(3L, true)]
    public void ALiteralsElementIsJudgedAgainstTheRefinedSlotItsTupleCouldEnter(long held, bool expected)
    {
        var element = HandBuiltRefinements.Local(h.Int, "n");
        var needed = HandBuiltRefinements.Need(Written(h.Literal(1L), element), Union(Tuple(wide, wide), Tuple(wide, small), h.String));
        var (refused, refinements) = Analyzed(new SourceRoot(
            HandBuiltModel.Block(HandBuiltRefinements.Give(element, h.Literal(held)), needed), null, MistAssembly.Synthetic, Member: null));

        Assert.Equal((null, expected), (refused, refinements.Proves(element, small)));
    }

    [Theory]
    [InlineData(30L, "(Int64, Int64)")]
    [InlineData(3L, null)]
    public void ADefaultEntrysTupleNamesTheOneItsElementsProve(long written, string? expected)
    {
        var value = Written(h.Literal(1L), h.Literal(written));
        var field = new Field("F", Union(Tuple(wide, wide), Tuple(wide, small), h.String), default, new MemberModifiers());
        var root = new SourceRoot(value, null, MistAssembly.Synthetic, Member: null) { Initializes = field, DefaultOverridePath = ["F"] };

        Assert.Equal(expected, Entered(value, root));
    }

    [Fact]
    public void ATupleNoSingleOtherConstituentHoldsIsRefused()
    {
        var value = HandBuiltRefinements.Local(Tuple(h.Int, h.Int, h.Int), "t");
        var (left, right, narrow) = (Tuple(wide, h.Int, h.Int), Tuple(h.Int, wide, h.Int), Tuple(h.Int, h.Int, small));

        Assert.Equal("MIST0272", Analyzed(Needed(value, Union(left, right, narrow))).Refused);
        Assert.Null(Analyzed(Needed(value, Union(left, narrow))).Refused);
    }

    [Theory]
    [InlineData("Small, Int64", null, "Int64")]
    [InlineData("Small, Single, Decimal", "MIST0272", null)]
    public void AValueConvertedWithAsIsProvenAsACastsOperandIs(string target, string? refused, string? expected)
    {
        var value = HandBuiltRefinements.Local(h.Int);

        Assert.Equal((refused, expected), Judged(value, Evaluated(Widened(value, Union([.. target.Split(", ").Select(Named)])))));
    }

    [Theory]
    [InlineData("Int32", "Small, Int64", null, "Int64")]
    [InlineData("Small", "Small, Int64", null, null)]
    [InlineData("Int32", "Small, Single, Decimal", "MIST0272", null)]
    public void AnImplicitConversionsOperandIsProvenAsAnArgumentIs(string operand, string parameter, string? refused, string? expected)
    {
        var value = HandBuiltRefinements.Local(Named(operand));
        var union = Union([.. parameter.Split(", ").Select(Named)]);
        var read = new ElementReadExpression(HandBuiltModel.Node(), Named(operand));
        var loop = Loop(Named(operand), h.String, Converted(read, union));
        var parts = new TupleDeconstructionStatement(
            [new LocalVariable("a", h.String), new LocalVariable("b", h.Int)], HandBuiltRefinements.Local(Tuple(Named(operand), h.Int), "p"), [Converted(read, union), null])
        { HasExplicitTypes = true };

        Assert.Equal((refused, expected), Judged(value, Evaluated(Converted(value, union))));
        foreach(var statement in new Statement[] { loop, parts })
        {
            Assert.Equal((refused, expected), Judged(read, new SourceRoot(statement, null, MistAssembly.Synthetic, Member: null)));
        }
    }

    [Theory]
    [InlineData("Small, Int64", null, "Int64")]
    [InlineData("Small, Single, Decimal", "MIST0272", null)]
    public void AnElementOfAnOperandsLiteralIsProvenForItsSlot(string slot, string? refused, string? expected)
    {
        var element = HandBuiltRefinements.Local(h.Int, "n");
        var operation = Added(
            HandBuiltRefinements.Local(h.String, "l"), Written(h.Literal("a"), element), Tuple(h.String, Union([.. slot.Split(", ").Select(Named)])));
        var compound = new CompoundAssignmentExpression(
            HandBuiltModel.Node(), operation.Left, BinaryOperatorKind.Add, operation.Right, h.String, operation.Operator, IncrementForm.None)
        { ParameterTypes = operation.ParameterTypes };

        Assert.Equal((refused, expected), Judged(element, Evaluated(operation)));
        Assert.Equal((refused, expected), Judged(element, Evaluated(compound)));
    }

    [Theory]
    [InlineData("Small, Int64", null, "Int64")]
    [InlineData("Small, Single, Decimal", "MIST0272", null)]
    public void AnElementIsProvenForItsSlotWhereItsLiteralEntersAUnion(string slot, string? refused, string? expected)
    {
        var tuple = Tuple(Union([.. slot.Split(", ").Select(Named)]), h.String);
        foreach(var target in new[] { Union(tuple, wide), Union(tuple, h.Built.Type("Void")), Union(tuple, Tuple(h.String, h.String)) })
        {
            var element = HandBuiltRefinements.Local(h.Int, "n");
            var literal = Written(element, h.Literal("a"));

            Assert.Equal((refused, expected), Judged(element, Needed(literal, target)));
            Assert.Equal((refused, expected), Judged(element, Needed(Written(literal, h.Literal(1L)), Tuple(target, h.Int))));
        }
    }

    [Fact]
    public void ALiteralOfAUnionsOwnTupleOwesNothingToTheOthers()
    {
        var element = HandBuiltRefinements.Local(h.Int, "n");

        Assert.Equal((null, null), Judged(element,
            Needed(Written(element, h.Literal("a")), Union(Tuple(Union(small, h.Built.Type("Single")), h.String), Tuple(h.Int, h.String)))));
    }

    [Theory]
    [InlineData("declared")]
    [InlineData("literal")]
    [InlineData("optional")]
    [InlineData("in a union")]
    [InlineData("as")]
    [InlineData("foreach")]
    [InlineData("optional foreach")]
    [InlineData("deconstructed")]
    [InlineData("operand")]
    public void AStoredTuplesNestedTupleIsRefusedWhereNoSingleOtherConstituentHoldsIt(string position)
    {
        var (left, right, narrow) = (Tuple(wide, h.Int, h.Int), Tuple(h.Int, wide, h.Int), Tuple(h.Int, h.Int, small));

        Assert.Equal("MIST0272", Analyzed(Nesting(position, left, right, narrow)).Refused);
        Assert.Null(Analyzed(Nesting(position, left, narrow)).Refused);
    }

    [Fact]
    public void ALiteralsNestedTupleIsNotJudgedAgainstAConstituentTheLiteralNeedNotEnter()
    {
        var stored = HandBuiltRefinements.Local(Tuple(h.Int, h.Int, h.Int), "t");
        var (left, right, narrow) = (Tuple(wide, h.Int, h.Int), Tuple(h.Int, wide, h.Int), Tuple(h.Int, h.Int, small));

        Assert.Null(Analyzed(Needed(Written(h.Literal(3L), stored), Union(Tuple(small, Union(left, narrow)), Tuple(wide, Union(left, right, narrow))))).Refused);
    }

    [Theory]
    [InlineData("declared")]
    [InlineData("optional")]
    [InlineData("in a union")]
    [InlineData("as")]
    [InlineData("foreach")]
    [InlineData("deconstructed")]
    [InlineData("operand")]
    public void AStoredTuplesElementIsRefusedWhereNoPlainConstituentTakesIt(string position)
    {
        Assert.Equal("MIST0272", Analyzed(Holding(position, small, h.Built.Type("Single"), h.Built.Type("Decimal"))).Refused);
        Assert.Null(Analyzed(Holding(position, small, wide)).Refused);
        Assert.Null(Analyzed(Holding(position, h.String, wide)).Refused);
    }

    [Theory]
    [InlineData("Small, Single, Decimal", true, 5L, null)]
    [InlineData("Small, Single, Decimal", true, 30L, "MIST0272")]
    [InlineData("Small, BigPos, Single, Decimal", false, 20L, "MIST0272")]
    public void AStoredTuplesElementIsProvenByTheNarrowingInForceForTheConstituentItsTypeSelects(
        string slot, bool below, long bound, string? refused)
    {
        var tuple = (TupleType)Tuple(h.String, h.Int);
        var stored = new LocalVariable("t", tuple);
        var element = new MemberAccessExpression(
            HandBuiltModel.Node(), HandBuiltRefinements.Read(stored, 1), "Item2", h.Int, member: new FieldResult(tuple.PositionalFields[1], tuple, []));
        var needed = HandBuiltRefinements.Need(HandBuiltRefinements.Read(stored, 2), Tuple(h.String, Union([.. slot.Split(", ").Select(Named)])));
        var narrowed = HandBuiltRefinements.If(h.Binary(element, below ? BinaryOperatorKind.LessThan : BinaryOperatorKind.GreaterThan, h.Literal(bound)), needed);
        var declared = new LocalDeclarationStatement(stored, HandBuiltRefinements.Local(tuple, "given"));

        Assert.Equal(refused, Analyzed(new SourceRoot(HandBuiltModel.Block(declared, narrowed), null, MistAssembly.Synthetic, Member: null)).Refused);
    }

    private SourceRoot Holding(string position, params IMistType[] constituents)
    {
        return Positioned(position, h.Int, Union(constituents));
    }

    private SourceRoot Nesting(string position, params IMistType[] constituents)
    {
        var missing = h.Built.Type("Void");
        var inner = Tuple(h.Int, h.Int, h.Int);

        return position == "optional foreach"
            ? new SourceRoot(Loop(Union(inner, missing), Union([.. constituents, missing])), null, MistAssembly.Synthetic, Member: null)
            : Positioned(position, inner, Union(constituents));
    }

    private SourceRoot Positioned(string position, IMistType held, IMistType slot)
    {
        var missing = h.Built.Type("Void");
        var (stored, entered) = (Tuple(h.String, held), Tuple(h.String, slot));
        var value = HandBuiltRefinements.Local(stored, "t");

        return new SourceRoot(position switch
        {
            "declared" => HandBuiltRefinements.Need(value, entered),
            "literal" => HandBuiltRefinements.Need(Written(h.Literal("a"), HandBuiltRefinements.Local(held, "n")), Union(entered, wide)),
            "optional" => HandBuiltRefinements.Need(HandBuiltRefinements.Local(Union(stored, missing), "o"), Union(entered, missing)),
            "in a union" => HandBuiltRefinements.Need(value, Union(entered, wide)),
            "as" => HandBuiltRefinements.Evaluate(Widened(value, entered)),
            "foreach" => Loop(stored, entered),
            "deconstructed" => new TupleDeconstructionStatement(
                [new LocalVariable("a", entered), new LocalVariable("b", h.Int)], HandBuiltRefinements.Local(Tuple(stored, h.Int), "p"))
            { HasExplicitTypes = true },
            _ => HandBuiltRefinements.Evaluate(Added(HandBuiltRefinements.Local(h.String, "l"), value, entered)),
        }, null, MistAssembly.Synthetic, Member: null);
    }

    private ImplicitConversionExpression Converted(Expression value, IMistType parameter)
    {
        var called = new CastOperator(h.String, new Parameter("r", parameter), isImplicit: true, new MemberModifiers { IsStatic = true });
        return new ImplicitConversionExpression(HandBuiltModel.Node(), value, h.String, [new ConversionFunction(called, parameter, h.String)]);
    }

    private ForEachStatement Loop(IMistType element, IMistType variable, ImplicitConversionExpression? conversion = null)
    {
        var array = h.Built.Interner.GetOrCreateConstructedType(h.Built.Type("Array<,>"), [element, h.Built.Type("Unknown")]);
        return new ForEachStatement(new LocalVariable("each", variable), HandBuiltRefinements.Local(array, "items"), HandBuiltModel.Block(), elementConversion: conversion);
    }

    private static AsExpression Widened(Expression value, IMistType target)
    {
        return new AsExpression(HandBuiltModel.Node(), value, target, AsConversionKind.Widening, null, target);
    }

    private static SourceRoot Needed(Expression value, IMistType target)
    {
        return new SourceRoot(HandBuiltRefinements.Need(value, target), null, MistAssembly.Synthetic, Member: null);
    }

    private ITupleType Tuple(params IMistType[] elements)
    {
        return h.Built.Interner.GetOrCreateTupleType(elements);
    }

    private TupleLiteralExpression Written(params Expression[] elements)
    {
        return new TupleLiteralExpression(HandBuiltModel.Node(), elements, [.. elements.Select(_ => (string?)null)], Tuple([.. elements.Select(element => element.Type)]));
    }

    private BinaryExpression Added(Expression left, Expression right, IMistType taken, IMistType? takenLeft = null)
    {
        IMistType[] parameters = [takenLeft ?? left.Type, taken];
        return new BinaryExpression(HandBuiltModel.Node(), left, BinaryOperatorKind.Add, right, h.Int)
        {
            Operator = new Operator(OperatorKind.Plus, h.Int, [new Parameter("l", parameters[0]), new Parameter("r", parameters[1])], new MemberModifiers { IsStatic = true }),
            ParameterTypes = parameters,
        };
    }

    private static SourceRoot Evaluated(Expression value)
    {
        return new SourceRoot(HandBuiltRefinements.Evaluate(value), null, MistAssembly.Synthetic, Member: null);
    }

    private IMistType Named(string name)
    {
        return name switch
        {
            "Small" => small,
            "BigPos" => bigPos,
            _ => h.Built.Type(name),
        };
    }

    private UnionType Union(params IMistType[] constituents)
    {
        return (UnionType)h.Built.Interner.GetOrCreateUnionType(constituents);
    }

    private string? Entered(object position, SourceRoot root)
    {
        var (refused, entered) = Judged(position, root);
        Assert.Null(refused);
        return entered;
    }

    private (string? Refused, string? Entered) Judged(object position, SourceRoot root, FlowGraphs? graphs = null)
    {
        var (refused, refinements) = Analyzed(root, graphs);
        return (refused, refinements.EnteredAs(position)?.Constituent.Name);
    }

    private (string? Refused, SlotRefinements Refinements) Analyzed(SourceRoot root, FlowGraphs? graphs = null)
    {
        var diagnostics = new DiagnosticBag();
        var analyzer = new RefinementAnalyzer();
        var context = h.Built.Context(analyzer, diagnostics, [root], graphs: graphs);
        analyzer.Analyze(context);
        return (diagnostics.ToImmutableArray().SingleOrDefault()?.Number.Value, context.Refinements);
    }
}