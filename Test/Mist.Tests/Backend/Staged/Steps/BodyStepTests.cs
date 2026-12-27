using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.Backends.CSharpTranspiler.Staged.Requests;
using Mist.Backends.CSharpTranspiler.Staged.Steps;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.ProgramModel.Model;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.Backend.Staged.Steps;

[Trait("Tier", "1")]
public sealed class BodyStepTests
{
    private readonly LifetimeFragments f = new();

    private LoweredBody Lower(Method method)
    {
        return BodyLowering.Lower(new BodyRequest(method, method.Body!, TypeSubstitution.Empty, LifetimePlan.Empty,
            new([]), f.Boolean, f.Int32, new()));
    }

    private ConstructedType ArrayType()
    {
        return new ConstructedType(f.Model.Type("Array<,>"), [f.Int32, new UnknownValueType(f.Int32)]);
    }

    [Fact]
    public void ArrayIterationReadsCollectionOnceAndTestsBeforeReadingElement()
    {
        var array = new Parameter("items", ArrayType());
        var each = new ForEachStatement(new LocalVariable("item", f.Int32), LifetimeFragments.Ref(array), Block(new BreakStatement()));
        var steps = Lower(f.Function("Visit", Block(each), array)).Block.Statements;

        var scope = Assert.IsType<LoweredBlock>(Assert.Single(steps));
        Assert.True(scope.Statements is [Declare { Initial: Copy }, Declare { Initial: ArrayLength }, Declare, Loop]);
        var body = Assert.IsType<Loop>(scope.Statements[^1]).Body;
        Assert.True(body.Statements is [Declare { Initial: BinaryOperation { Kind: BinaryOperatorKind.LessThan } },
            Branch { Otherwise.Statements: [Break] }, Declare { Initial: Read { Place: ElementPlace } },
            LoweredBlock { Statements: [Break] }, Declare { Initial: BinaryOperation { Kind: BinaryOperatorKind.Add } }, Store]);
    }

    [Fact]
    public void ABlockStopsAtTheFirstStepThatLeavesIt()
    {
        var unreached = LifetimeFragments.Run(f.Call(f.Risky));
        var loop = new WhileStatement(Literal(f.Boolean, true), Block(new BreakStatement(), unreached));
        var method = new Method("Leave", f.Int32, [], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = f.Sink,
            Body = Block(loop, LifetimeFragments.Return(Literal(f.Int32, 1)), unreached),
        };

        var steps = Lower(method).Block.Statements;

        Assert.True(steps is [Loop, Return]);
        Assert.True(Assert.IsType<Loop>(steps[0]).Body.Statements is [.., LoweredBlock { Statements: [Break] }]);
    }

    [Fact]
    public void IndexedStoreCapturesIndexBeforeRightOperandChangesIt()
    {
        var array = ArrayType();
        var local = new LocalVariable("items", array);
        var index = new LocalVariable("index", f.Int32);
        var target = new IndexExpression(Node(), LifetimeFragments.Ref(local), LifetimeFragments.Ref(index), f.Int32);
        var write = new AssignmentExpression(Node(), target, LifetimeFragments.Assign(index, Literal(f.Int32, 1)), f.Int32);
        var create = new ArrayCreationExpression(Node(), f.Int32, Literal(f.Int32, 3), array);
        var body = Block(LifetimeFragments.Declare(local, create), LifetimeFragments.Declare(index, Literal(f.Int32, 0)), LifetimeFragments.Run(write));
        var steps = Lower(f.Function("Set", body)).Block.Statements;

        Assert.True(steps is [Declare { Initial: AllocateArray }, Declare, Declare { Initial: Copy }, Declare { Initial: Copy }, Store, Store]);
        var element = Assert.IsType<ElementPlace>(Assert.IsType<Store>(steps[^1]).Target);
        Assert.Same(Assert.IsType<Declare>(steps[2]).Local, Assert.IsType<LocalValue>(element.Holder).Local);
        Assert.Same(Assert.IsType<Declare>(steps[3]).Local, Assert.IsType<LocalValue>(element.Index).Local);
    }

    [Fact]
    public void StorePreservesBothPartsOfTheElementWhenTheValueOverwritesBoth()
    {
        var array = ArrayType();
        var items = new Parameter("items", array);
        var index = new Parameter("index", f.Int32);
        var target = new IndexExpression(Node(), LifetimeFragments.Ref(items), LifetimeFragments.Ref(index), f.Int32);
        var newArray = new ArrayCreationExpression(Node(), f.Int32, Literal(f.Int32, 3), array);
        var changeArray = new AssignmentExpression(Node(), LifetimeFragments.Ref(items), newArray, array);
        var changeIndex = new AssignmentExpression(Node(), LifetimeFragments.Ref(index), Literal(f.Int32, 1), f.Int32);
        var incoming = new IndexExpression(Node(), changeArray, changeIndex, f.Int32);
        var write = new AssignmentExpression(Node(), target, incoming, f.Int32);
        var body = Block(LifetimeFragments.Run(write));
        var steps = Lower(f.Function("Set", body, items, index)).Block.Statements;

        var element = Assert.IsType<ElementPlace>(Assert.IsType<Store>(steps[^1]).Target);
        Assert.Same(Assert.IsType<Declare>(steps[0]).Local, Assert.IsType<LocalValue>(element.Holder).Local);
        Assert.Same(Assert.IsType<Declare>(steps[1]).Local, Assert.IsType<LocalValue>(element.Index).Local);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OnlyTheUndecidedArmCallsTheRightOperand(bool conjunction)
    {
        var predicate = new Method("Test", f.Boolean, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        var kind = conjunction ? BinaryOperatorKind.LogicalAnd : BinaryOperatorKind.LogicalOr;
        var value = new BinaryExpression(Node(), f.Condition(), kind, f.Call(predicate), f.Boolean);
        var body = Block(LifetimeFragments.Declare(f.Flag, Literal(f.Boolean, true)), LifetimeFragments.Declare(new LocalVariable("answer", f.Boolean), value));
        var steps = Lower(f.Function("Choose", body)).Block.Statements;

        var branch = Assert.IsType<Branch>(steps[2]);
        var evaluate = conjunction ? branch.Then : branch.Otherwise!;
        var decided = conjunction ? branch.Otherwise! : branch.Then;
        Assert.True(evaluate.Statements is [Declare { Initial: Call }, Store]);
        Assert.Equal(!conjunction, Assert.IsType<Constant>(Assert.IsType<Store>(Assert.Single(decided.Statements)).Value).Value);
    }

    [Fact]
    public void InterpolationReadsAndConvertsEachFieldBeforeJoining()
    {
        var text = f.Model.Type("String");
        var field = new Field("x", f.Int32, OwnershipKind.Unrestricted, default) { DeclaringType = f.Box };
        var hole = new InterpolatedStringHole(LifetimeFragments.Ref(field));
        var value = new InterpolatedStringExpression(Node(), [hole, new InterpolatedStringText("/"), hole], text);
        var describe = new Method("Describe", text, [], default) { DeclaringType = f.Box, Body = Block(LifetimeFragments.Return(value)) };
        var steps = Lower(describe).Block.Statements;

        Assert.True(steps is [Declare { Initial: Read }, Declare { Initial: Mist.Backends.CSharpTranspiler.Staged.Data.Convert { Kind: ConvertKind.Text } },
            Declare { Initial: Read }, Declare { Initial: Mist.Backends.CSharpTranspiler.Staged.Data.Convert { Kind: ConvertKind.Text } },
            Declare { Initial: BinaryOperation { Kind: BinaryOperatorKind.Concatenate } }, Declare { Initial: BinaryOperation }, Return]);
    }

    [Fact]
    public void DelegationReachesTheSelectedConstructorBeforeTheBody()
    {
        var target = new Constructor("Box", f.Box, [new Parameter("x", f.Int32)], default) { DeclaringType = f.Box };
        var chain = new Constructor("Box", f.Box, [], default)
        {
            DeclaringType = f.Box,
            ChainedConstructor = target,
            ChainKind = ConstructorChainKind.This,
            Body = Block(LifetimeFragments.Run(f.Call(f.Risky))),
        };
        chain.ChainArgumentsList.Add(Literal(f.Int32, 0));
        var result = Lower(chain);

        Assert.True(result.Block.Statements is [DelegateConstruction, Evaluate]);
        Assert.Contains(MethodKey.Plain(target), result.References.Calls);
    }

    [Fact]
    public void ForBreakLeavesBeforeTheIterator()
    {
        var i = new LocalVariable("i", f.Int32);
        var loop = new ForStatement(LifetimeFragments.Declare(i, Literal(f.Int32, 0)), Literal(f.Boolean, true),
            LifetimeFragments.Assign(i, Literal(f.Int32, 1)), Block(new BreakStatement()));
        var scope = Assert.IsType<LoweredBlock>(Assert.Single(Lower(f.Function("Once", Block(loop))).Block.Statements));
        Assert.True(scope.Statements is [Declare, Loop { Body.Statements: [Branch, LoweredBlock { Statements: [Break] }, Store] }]);
    }

    [Fact]
    public void WhileRecomputesTheNegatedTestInsideTheLoop()
    {
        var condition = new UnaryExpression(Node(), UnaryOperatorKind.LogicalNot, f.Condition(), f.Boolean);
        var loop = new WhileStatement(condition, Block(LifetimeFragments.Run(LifetimeFragments.Assign(f.Flag, Literal(f.Boolean, true)))));
        var body = Block(LifetimeFragments.Declare(f.Flag, Literal(f.Boolean, false)), loop);
        var result = Lower(f.Function("Check", body));

        Assert.True(result.Block.Statements is [Declare, Loop
        {
            Body.Statements: [
            Declare { Initial: UnaryOperation { Kind: UnaryOperatorKind.LogicalNot } },
            Branch { Otherwise.Statements: [Break] }, LoweredBlock { Statements: [Store] }]
        }]);
    }

    [Fact]
    public void ArithmeticKeepsTheFirstCallBeforeTheSecond()
    {
        var left = f.Call(f.Risky);
        var right = f.Call(f.Risky);
        var product = new BinaryExpression(Node(), left, BinaryOperatorKind.Multiply, right, f.Int32);
        var method = new Method("Product", f.Int32, [], default) { DeclaringType = f.Box, Body = Block(LifetimeFragments.Return(product)) };
        var steps = Lower(method).Block.Statements;

        Assert.Same(left, Assert.IsType<Declare>(steps[0]).Initial!.Origin);
        Assert.Same(right, Assert.IsType<Declare>(steps[1]).Initial!.Origin);
        Assert.True(steps[2] is Declare { Initial: BinaryOperation { Kind: BinaryOperatorKind.Multiply } });
        _ = Assert.IsType<Return>(steps[3]);
    }

    [Fact]
    public void UnsupportedStatementsAbortTheBodyWithTheirKind()
    {
        var method = f.Function("Missing", Block(new ForEachStatement(f.Flag, Literal(f.Boolean, false), Block())));
        var failure = Assert.Throws<UnsupportedConstructException>(() => Lower(method));
        Assert.Contains("foreach", failure.Message);
    }
}