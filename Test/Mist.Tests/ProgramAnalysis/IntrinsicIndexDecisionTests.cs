using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltRefinements;

namespace Mist.Tests.ProgramAnalysis;

public sealed class IntrinsicIndexDecisionTests
{
    [Theory]
    [Trait("Tier", "4")]
    [InlineData("int[3] value = [10, 20, 30]; var e = value[1];", "ArrayBounds", "Standard.Int32")]
    [InlineData("Span<int> value = stackalloc int[3]; var e = value[1];", "SpanBounds", "Standard.Int32")]
    [InlineData("ReadOnlySpan<int> readOnlySpan = stackalloc int[3]; var e = readOnlySpan[1];", "SpanBounds", "Standard.Int32")]
    [InlineData("string value = \"abc\"; var e = value[1];", "Standard.Int32", "Standard.Char")]
    public void StandardDeclarationsSupplyTheBoundParameterAndNoIndexer(string statement, string parameter, string element)
    {
        var (model, body) = BindStandard(statement);
        var access = LastAccess(body);

        Assert.Null(access.Indexer);
        Assert.Equal(parameter, access.ParameterType?.FullyQualifiedName);
        Assert.Same(model.TypesByFQN[element], access.Type);
    }

    [Fact]
    [Trait("Tier", "4")]
    public void BindingAFromEndIndexLeavesNoAssignmentSlotAndRetainsRangeProof()
    {
        var (model, body) = BindStandard("int[3] value = [10, 20, 30]; var e = value[^1];");
        var access = LastAccess(body);
        var h = new HandBuiltModel();

        Assert.Null(access.ParameterType);
        Assert.Null(access.Indexer);
        var offset = Assert.IsType<UnaryExpression>(access.Index);
        var operand = Assert.IsType<LiteralExpression>(offset.Operand);
        var integer = model.TypesByFQN["Standard.Int32"];
        Assert.Equal(UnaryOperatorKind.FromEnd, offset.OperatorKind);
        Assert.Equal(1, operand.Value);
        Assert.Same(integer, operand.Type);
        Assert.Same(integer, access.Type);
        Assert.Empty(h.Analyze(new AssignabilityAnalyzer(), body));
        Assert.Empty(h.Analyze(new RefinementAnalyzer(), body));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("array", 0L, 2L)]
    [InlineData("string", 0L, 2L)]
    [InlineData("string", null, 1L)]
    public void ComputedPositionsWithoutAnAssignmentSlotAreProvenByRangeAnalysis(string receiver, long? start, long end)
    {
        var h = new HandBuiltRefinements();
        var type = receiver == "array" ? h.Sequence(length: 3) : h.String;
        Expression value = receiver == "array" ? Local(type) : h.Literal("abc");
        Expression position = start is { } low ? h.Slice(h.Literal(low), h.Literal(end)) : h.Back(h.Literal(end));
        var access = new IndexExpression(HandBuiltModel.Node(), value, position, start is not null ? type : h.Built.Type("Char"));
        var body = HandBuiltModel.Block(Evaluate(access));

        Assert.Empty(h.Built.Analyze(new AssignabilityAnalyzer(), body));
        Assert.Empty(h.Built.Analyze(new RefinementAnalyzer(), body));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("Int32", false)]
    [InlineData("SByte", false)]
    [InlineData("Byte", false)]
    [InlineData("Int16", false)]
    [InlineData("UInt16", false)]
    [InlineData("Char", false)]
    [InlineData("Color", false)]
    [InlineData("Counter", false)]
    [InlineData("Int32", true)]
    [InlineData("Char", true)]
    public void AnIndexThatReachesInt_IsJudgedOnlyForItsBoundsAtEveryIntrinsicIndexer(string source, bool literal)
    {
        var h = new HandBuiltRefinements();
        var types = new[]
        {
            h.Sequence(length: 3),
            h.Sequence(),
            h.Sequence("Span", 3),
            h.Sequence("ReadOnlySpan", 3),
            h.String,
        };
        var statements = new List<Statement>();
        var writtenType = source switch
        {
            "Color" => (ProgramModel.Contracts.Types.IMistType)HandBuiltModel.Enum("Color", h.Built.Type("Byte")),
            "Counter" => HandBuiltModel.Class("Counter"),
            _ => h.Built.Type(source),
        };
        var local = Local(writtenType, "i");
        if(!literal)
        {
            statements.Add(Give(local, h.Literal(source == "Char" ? (object)'a' : 1L, writtenType)));
        }

        foreach(var (receiverType, index) in types.Select((type, i) => (type, i)))
        {
            var receiver = Local(receiverType, $"receiver{index}");
            var isString = index == 4;
            var isWrite = !literal && index is 0 or 2;
            Expression value = literal ? h.Literal(source == "Char" ? (object)'a' : 1L, writtenType) : Read(local.Local);
            var parameter = isString ? h.Int : h.Between(h.Int, 0L, 2L, index < 2 ? "ArrayBounds" : "SpanBounds");
            if(writtenType is ClassType counter && source == "Counter")
            {
                var conversion = HandBuiltModel.Conversion(counter, counter, h.Int);
                value = new ImplicitConversionExpression(HandBuiltModel.Node(), value, parameter,
                    [new ConversionFunction(conversion, writtenType, h.Int)]);
            }

            statements.Add(Give(receiver, isString ? h.Literal("abc") : h.Array(3, index < 2 ? "Array" : index == 2 ? "Span" : "ReadOnlySpan", erased: index == 1)));
            var element = isString ? h.Built.Type("Char") : h.Int;
            IndexExpression readAt()
            {
                return new(HandBuiltModel.Node(), Read(receiver.Local), value, element) { ParameterType = parameter };
            }

            var read = Local(element, $"read{index}");
            statements.Add(Give(read, readAt()));
            if(isWrite)
            {
                statements.Add(Evaluate(Assign(readAt(), read)));
            }
        }

        var body = HandBuiltModel.Block([.. statements]);
        Assert.Empty(h.Built.Analyze(new AssignabilityAnalyzer(), body));
        Assert.All(h.Built.Analyze(new RefinementAnalyzer(), body),
            diagnostic => Assert.Contains(diagnostic.Number.Value, new[] { "MIST0274", "MIST0275" }));
    }

    private static (ProgramModel.Model.ProgramModel Model, Block Body) BindStandard(string statement)
    {
        var model = StandardModelProbe.Build(statement, out var diagnostics);
        Assert.Empty(diagnostics.Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));
        var run = Assert.IsType<ClassType>(model.TypesByFQN["Probe.Probe"]).MethodsList.Single(method => method.Name == "Run");
        return (model, run.Body!);
    }

    private static IndexExpression LastAccess(Block body)
    {
        return Assert.IsType<IndexExpression>(body.Statements.OfType<LocalDeclarationStatement>().Last().Initializer);
    }
}