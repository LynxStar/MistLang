using System.Reflection;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed partial class ExplicitCastBindingTests
{
    [Fact]
    public void OnlyTheSelectedAssemblySuppliesExplicitCastDecisions()
    {
        var target = typeof(ExplicitCastBindingTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;
        var compiler = typeof(ExpressionBinder).Assembly;
        foreach(var type in new[] { typeof(ExplicitCastBinding), typeof(IExplicitCastSteps), typeof(ExplicitCastConversion) })
        {
            Assert.Equal(target, type.Assembly.GetName().Name);
            Assert.Equal(target == compiler.GetName().Name, compiler.GetType(type.FullName!) is not null);
        }
    }

    [Theory]
    [InlineData(false, false, false, "literal tupleOperand unary resolve regex tuple trials best copy enum packed publish")]
    [InlineData(true, false, true, "literal resolve flags tupleOperand unary regex tuple trials best copy enum packed publish")]
    [InlineData(true, false, false, "literal resolve flags tupleOperand unary regex tuple trials best copy enum packed publish")]
    [InlineData(true, true, true, "tupleOperand unary resolve regex tuple trials best copy enum packed publish")]
    public void OnlyAWrittenFlagsLiteralResolvesBeforeItsOperand(bool flags, bool negated, bool hasFlagsTarget, string expected)
    {
        var steps = new Steps { FlagsLiteral = flags, HasFlagsTarget = hasFlagsTarget };
        var node = Node();
        if(negated)
        {
            node.Operand = new NegateUnaryNode { Operand = node.Operand };
        }

        steps.ExpectedContext = flags && !negated && hasFlagsTarget ? steps.FlagType : null;
        var result = ExplicitCastBinding.Bind(node, steps);

        Assert.Same(steps.Published, result);
        Assert.Equal(expected, string.Join(' ', steps.Events));
        Assert.Equal(1, steps.Resolutions);
        Assert.Same(steps.Target, steps.ResultType);
    }

    [Fact]
    public void RegexAdmissionPrecedesTrialsAndSelection()
    {
        var steps = new Steps { RegexAdmitted = true };

        var result = ExplicitCastBinding.Bind(Node(), steps);

        Assert.Same(steps.RegexValue, result);
        Assert.Equal("literal tupleOperand unary resolve regex", string.Join(' ', steps.Events));
    }

    [Theory]
    [InlineData(false, "literal tupleOperand bindTuple resolve regex tuple deferred trials tupleTarget convertTuple publish")]
    [InlineData(true, "literal tupleOperand bindTuple resolve regex tuple deferred trials tupleTarget settleTarget convertTuple publish")]
    public void DirectTupleConversionPrecedesOperatorsAndSettlesOnlyDeferredElements(bool deferred, string expected)
    {
        var steps = new Steps { Tuple = true, Deferred = deferred, DirectTuple = true };

        var result = ExplicitCastBinding.Bind(Node(), steps);

        Assert.Same(steps.Published, result);
        Assert.Equal(expected, string.Join(' ', steps.Events));
        Assert.Equal(deferred, steps.FullTrials);
        Assert.Same(steps.Target, steps.ResultType);
        Assert.Empty(steps.PublishedCandidates!);
        Assert.Same(steps.Converted, steps.PublishedOperand);
    }

    [Theory]
    [InlineData(false, 0, "literal tupleOperand unary resolve regex tuple trials best copy enum packed publish")]
    [InlineData(false, 1, "literal tupleOperand unary resolve regex tuple trials best called closing convert publish")]
    [InlineData(false, 2, "literal tupleOperand unary resolve regex tuple trials best copy enum packed publish")]
    [InlineData(true, 0, "literal tupleOperand bindTuple resolve regex tuple deferred trials tupleTarget best settleNone copy enum packed publish")]
    [InlineData(true, 1, "literal tupleOperand bindTuple resolve regex tuple deferred trials tupleTarget best settleValue called closing convert publish")]
    [InlineData(true, 2, "literal tupleOperand bindTuple resolve regex tuple deferred trials tupleTarget best settleNone copy enum packed publish")]
    public void OnlyUniqueSelectionRecordsEffectsAndChoosesTheParameterAndResult(bool deferred, int count, string expected)
    {
        var steps = new Steps { Tuple = deferred, Deferred = deferred };
        steps.Candidates = Enumerable.Range(0, count).Select(_ => new Candidate(steps.Parameter, steps.OperatorResult))
            .Cast<ICastCandidate>().ToArray();

        ((Value)steps.Converted).RejectTypeRead = count == 1;
        _ = ExplicitCastBinding.Bind(Node(), steps);

        Assert.Equal(expected, string.Join(' ', steps.Events));
        Assert.Same(steps.Candidates, steps.PublishedCandidates);
        Assert.Same(count == 1 ? steps.OperatorResult : steps.Target, steps.ResultType);
        Assert.Same(count == 1 ? steps.Converted : deferred ? steps.Settled : steps.Operand, steps.PublishedOperand);
        Assert.Equal(deferred, steps.FullTrials);
    }

    [Theory]
    [InlineData(true, true, true, true, ExplicitCastConversion.Explicit, false, "copy")]
    [InlineData(false, true, false, false, ExplicitCastConversion.Explicit, true, "copy enum classify lift")]
    [InlineData(false, true, false, false, ExplicitCastConversion.None, true, "copy enum classify lift")]
    [InlineData(false, true, false, false, ExplicitCastConversion.Identity, false, "copy enum classify")]
    [InlineData(false, true, false, false, ExplicitCastConversion.Implicit, false, "copy enum classify")]
    [InlineData(false, true, false, false, ExplicitCastConversion.Unclassified, false, "copy enum classify")]
    [InlineData(false, false, true, true, ExplicitCastConversion.Explicit, true, "copy enum packed integral classify lift")]
    [InlineData(false, false, true, true, ExplicitCastConversion.None, true, "copy enum packed integral classify lift")]
    [InlineData(false, false, true, true, ExplicitCastConversion.Implicit, false, "copy enum packed integral classify")]
    [InlineData(false, false, true, false, ExplicitCastConversion.Explicit, false, "copy enum packed integral")]
    [InlineData(false, false, false, true, ExplicitCastConversion.Explicit, false, "copy enum packed")]
    public void BuiltInLiftingKeepsTheCopyExceptionAndExactEnumAndPackedConditions(
        bool copy, bool isEnum, bool packed, bool integral, ExplicitCastConversion conversion, bool lift, string expected)
    {
        var steps = new Steps { Copy = copy, Enum = isEnum, Packed = packed, Integral = integral, Conversion = conversion };

        var result = ExplicitCastBinding.ResultType(steps.Operand.Type, steps.Target, steps);

        Assert.Same(lift ? steps.Lifted : steps.Target, result);
        Assert.Equal(expected, string.Join(' ', steps.Events));
    }

    private static CastExpressionUnaryNode Node()
    {
        return new CastExpressionUnaryNode
        {
            Operand = new PostfixExpressionUnaryNode { Primary = new PostfixNode() },
            TargetType = BindingFragments.TypeName("Target"),
        };
    }
}