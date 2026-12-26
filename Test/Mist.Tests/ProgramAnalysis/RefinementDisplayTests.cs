using Mist.Generated;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class RefinementDisplayTests
{
    [Theory]
    [InlineData(true, "await Later(1)", "(await Later(1)).N")]
    [InlineData(false, "Later(1).Drop()", "Later(1).Drop().N")]
    public void ATaskDropKeepsTheWrittenForm(bool awaited, string expected, string member)
    {
        var h = new HandBuiltRefinements();
        var task = new ClassType("Task<>", "Standard", null, null, null);
        var result = new ConstructedType(task, [h.Int]);
        var later = new Method("Later", result, [new Parameter("n", h.Int)], default);
        var call = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), later),
            [h.Literal(1L)], result, later, [h.Int]);
        var drop = new Method("Drop", h.Int, [], new MemberModifiers { IsIntrinsic = true }) { DeclaringType = task };
        var access = new MemberAccessExpression(HandBuiltModel.Node(), call, "Drop", h.Int);
        var completion = new InvocationExpression(awaited ? new AwaitExpressionUnaryNode() : HandBuiltModel.Node(), access, [], h.Int, drop, []);

        Assert.Equal(expected, RefinementFindings.Display(completion));
        Assert.Equal(member, RefinementFindings.Display(new MemberAccessExpression(HandBuiltModel.Node(), completion, "N", h.Int)));
        var converted = new ImplicitConversionExpression(HandBuiltModel.Node(), completion, h.Int, []);
        Assert.Equal(member, RefinementFindings.Display(new MemberAccessExpression(HandBuiltModel.Node(), converted, "N", h.Int)));
    }

    [Theory]
    [InlineData("new", "new Bag<Bag<int>>()")]
    [InlineData("cast", "(Bag<Bag<int>>)b")]
    [InlineData("array", "new Bag<Bag<int>>[3]")]
    [InlineData("stackalloc", "stackalloc Bag<Bag<int>>[3]")]
    [InlineData("other", "Bag<Bag<int>>")]
    public void AnExpressionSpellsPackArgumentsAsWritten(string form, string expected)
    {
        var h = new HandBuiltRefinements();
        var bag = new ClassType("Bag<>", "Probe", null, null, null);
        bag.TypeParametersList.Add(new TypeParameter("Ts", 0, bag.Scope, bag) { PackKind = TypePackKind.Unbracketed });
        var domain = new ClassType("Array<,>", "Standard", null, null, null);
        ConstructedType bagOf(IMistType element)
        {
            return new(bag, [new LiftedType(domain, new TypePackValue([element]))]);
        }

        var type = bagOf(bagOf(h.Int));
        var node = HandBuiltModel.Node();
        Expression expression = form switch
        {
            "new" => new NewExpression(node, type, [], null, [], []),
            "cast" => new CastExpression(node, HandBuiltRefinements.Local(type, "b"), type, [], type),
            "array" => new ArrayCreationExpression(node, type, h.Literal(3L), type),
            "stackalloc" => new StackallocExpression(node, type, h.Literal(3L), type),
            _ => new DefaultExpression(node, type),
        };

        Assert.Equal(expected, RefinementFindings.Display(expression));
    }

    [Fact]
    public void ACallReadsAsItsCalleeAndArguments()
    {
        var h = new HandBuiltRefinements();
        var zeroes = new Method("Zeroes", h.Sequence(), [new Parameter("n", h.Int)], new MemberModifiers());
        var call = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), zeroes),
            [HandBuiltRefinements.Local(h.Int, "n")], h.Sequence(), zeroes, [h.Int]);

        Assert.Equal("Zeroes(n).Length", RefinementFindings.Display(h.Length(call)));
    }

    [Theory]
    [InlineData("Postfix", "Add", "k++")]
    [InlineData("Prefix", "Subtract", "--k")]
    [InlineData("None", "Modulo", "k %= 1")]
    public void AnIncrementOrCompoundAssignmentReadsAsWritten(string form, string kind, string expected)
    {
        var h = new HandBuiltRefinements();
        var step = new CompoundAssignmentExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(h.Int, "k"), Enum.Parse<BinaryOperatorKind>(kind), h.Literal(1L), h.Int, null,
            Enum.Parse<IncrementForm>(form));

        Assert.Equal(expected, RefinementFindings.Display(step));
    }

    [Theory]
    [InlineData("Array", "new int[3]")]
    [InlineData("Span", "stackalloc int[3]")]
    public void ACreationReadsAsWritten(string sequence, string expected)
    {
        Assert.Equal(expected, RefinementFindings.Display(new HandBuiltRefinements().Array(3, sequence)));
    }

    [Fact]
    public void ADivisionGroupsTheSumItDivides()
    {
        var h = new HandBuiltRefinements();
        var sum = h.Binary(HandBuiltRefinements.Local(h.Int, "x"), BinaryOperatorKind.Add, h.Literal(1L), h.Int);

        Assert.Equal("(x + 1) / 4", RefinementFindings.Display(h.Binary(sum, BinaryOperatorKind.Divide, h.Literal(4L), h.Int)));
    }

    [Fact]
    public void AnExpandedSpreadReadsAsTheTupleItSpreads()
    {
        var h = new HandBuiltRefinements();
        var pair = new TupleType([h.Int, h.Int]);
        var source = new SpreadSourceExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(pair, "p"));
        var read = new SpreadSourceReadExpression(HandBuiltModel.Node(), source);

        Assert.Equal("p.Item1", RefinementFindings.Display(new MemberAccessExpression(HandBuiltModel.Node(), source, "Item1", h.Int)));
        Assert.Equal("p.Item2", RefinementFindings.Display(new MemberAccessExpression(HandBuiltModel.Node(), read, "Item2", h.Int)));
    }
}