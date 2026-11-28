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
using Budget = Mist.ProgramAnalysis.Facts.Budget;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class FactFlowTests
{
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public void ReserveChainsTheGuardAndExactProduct(bool capacityType, bool directArgument)
    {
        var h = new HandBuiltRefinements();
        var used = HandBuiltRefinements.Local(h.Int, "used");
        var capacity = HandBuiltRefinements.Local(capacityType ? h.Between(h.Int, 0L, 1_000_000L, "Capacity") : h.Int, "capacity");
        var doubled = HandBuiltRefinements.Local(h.Int, "doubled");
        var available = new Parameter("available", h.Int);
        var limit = new LocalVariable("available", h.Int) { Parameter = available };
        var neededType = h.Refine(h.Int, ComparisonKind.LessThanOrEqual, HandBuiltRefinements.Read(limit), null);
        var reserve = new Method("Reserve", h.Int, [new Parameter("needed", neededType), available], new MemberModifiers { IsReadonly = true });
        var product = h.Binary(capacity, BinaryOperatorKind.Multiply, h.Literal(2L), h.Int);
        var argument = directArgument ? product : doubled;
        var call = new InvocationExpression(HandBuiltModel.Node(), h.Literal(0L), [used, argument], h.Int, reserve, [neededType, h.Int]);
        var body = HandBuiltModel.Block(HandBuiltRefinements.If(h.Binary(used, BinaryOperatorKind.LessThanOrEqual, capacity),
            HandBuiltRefinements.Give(doubled, product), HandBuiltRefinements.Evaluate(call)));

        var findings = h.Built.Analyze(new RefinementAnalyzer(), body);

        if(capacityType)
        {
            Assert.Empty(findings);
        }
        else
        {
            Assert.Equal("MIST0277", Assert.Single(findings).Number.Value);
        }
    }

    [Fact]
    public void NeedsTenUsesTheCopiedValueAfterTheSourceIsReassigned()
    {
        var h = new HandBuiltRefinements();
        var x = HandBuiltRefinements.Local(h.Int, "x");
        var y = HandBuiltRefinements.Local(h.Int, "y");
        var random = new InvocationExpression(HandBuiltModel.Node(), h.Literal(0L), [], h.Int, null, []);
        var body = HandBuiltModel.Block(
            HandBuiltRefinements.Give(x, h.Literal(5L)),
            HandBuiltRefinements.Give(y, h.Binary(x, BinaryOperatorKind.Multiply, h.Literal(2L), h.Int)),
            HandBuiltRefinements.Evaluate(HandBuiltRefinements.Assign(x, random)),
            HandBuiltRefinements.Need(y, h.Refine(h.Int, ComparisonKind.Equal, 10L, "Ten")));

        Assert.Empty(h.Built.Analyze(new RefinementAnalyzer(), body));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACallRebindsTheMutableFieldWhenFieldEffectsMayWrite(bool writes)
    {
        var h = new HandBuiltRefinements();
        var owner = HandBuiltModel.Class("Owner");
        var field = new Field("count", h.Int, default, new MemberModifiers()) { DeclaringType = owner };
        var read = new FieldReferenceExpression(HandBuiltModel.Node(), field);
        var method = new Method("Touch", h.Int, [], new MemberModifiers { IsReadonly = !writes }) { DeclaringType = owner };
        var call = new InvocationExpression(HandBuiltModel.Node(), h.Literal(0L), [], h.Int, method, []);
        var body = HandBuiltModel.Block(HandBuiltRefinements.If(h.Binary(read, BinaryOperatorKind.GreaterThanOrEqual, h.Literal(0L)),
            HandBuiltRefinements.Evaluate(call), HandBuiltRefinements.Need(read, h.Refine(h.Int, ComparisonKind.GreaterThanOrEqual, 0L))));

        var findings = h.Built.Analyze(new RefinementAnalyzer(), body);

        if(writes)
        {
            Assert.Equal("MIST0272", Assert.Single(findings).Number.Value);
        }
        else
        {
            Assert.Empty(findings);
        }
    }

    [Fact]
    public void ARefCallForgetsTheArgumentsHolder()
    {
        var h = new HandBuiltRefinements();
        var x = HandBuiltRefinements.Local(h.Int, "x");
        var parameter = new Parameter("value", h.Int, new ParameterModifier(false, true, default, ByRefDirection.Ref));
        var method = new Method("Reset", h.Int, [parameter], new MemberModifiers());
        var call = new InvocationExpression(HandBuiltModel.Node(), h.Literal(0L), [x], h.Int, method, [h.Int]);
        var body = HandBuiltModel.Block(HandBuiltRefinements.Give(x, h.Literal(10L)), HandBuiltRefinements.Evaluate(call),
            HandBuiltRefinements.Need(x, h.Refine(h.Int, ComparisonKind.Equal, 10L, "Ten")));

        Assert.Equal("MIST0272", Assert.Single(h.Built.Analyze(new RefinementAnalyzer(), body)).Number.Value);
    }

    [Theory]
    [InlineData("borrowed", false, "MIST0272")]
    [InlineData("frozen", false, null)]
    [InlineData("borrowed", true, "MIST0272")]
    [InlineData("frozen", true, null)]
    public void ALendByLocationForgetsWhatWasKnownOfTheLentStruct(string tier, bool looped, string? expected)
    {
        var h = new HandBuiltRefinements();
        var ticket = (ConcreteType)LendingConventionTests.Type("linear struct");
        var count = new Field("N", h.Int, default, new MemberModifiers { IsReadonly = true }) { DeclaringType = ticket };
        ticket.FieldsList.Add(count);
        var t = HandBuiltRefinements.Local(ticket, "t");
        var read = OwnedSlotFragments.Access(t, count);
        var method = new Method("Punch", h.Int, [LendingConventionTests.Declared(ticket, tier)], new MemberModifiers { IsStatic = true, IsReadonly = true });
        var call = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), method), [t], h.Int, method, [ticket]);
        var made = new NewExpression(HandBuiltModel.Node(), ticket, [], constructor: null, initializer: [], parameterTypes: null);
        var need = HandBuiltRefinements.Need(read, h.Refine(h.Int, ComparisonKind.GreaterThanOrEqual, 0L));
        var flag = HandBuiltRefinements.Local(h.Bool, "flag");
        var body = HandBuiltModel.Block(HandBuiltRefinements.Give(t, made), HandBuiltRefinements.If(h.Binary(read, BinaryOperatorKind.GreaterThanOrEqual, h.Literal(0L)),
            looped ? new WhileStatement(flag, HandBuiltModel.Block(need, HandBuiltRefinements.Evaluate(call))) : HandBuiltModel.Block(HandBuiltRefinements.Evaluate(call), need)));

        Assert.Equal(expected, h.Built.Analyze(new RefinementAnalyzer(), body).SingleOrDefault()?.Number.Value);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CompoundAssignmentRecordsTheOldValueOnlyWhenTheSumFits(bool bounded)
    {
        var h = new HandBuiltRefinements();
        var total = HandBuiltRefinements.Local(h.Int, "total");
        var i = HandBuiltRefinements.Local(bounded ? h.Between(h.Int, 0L, 9L) : h.Int, "i");
        var compound = new CompoundAssignmentExpression(HandBuiltModel.Node(), total, BinaryOperatorKind.Add, i, h.Int, null, IncrementForm.None);
        var body = HandBuiltModel.Block(HandBuiltRefinements.Give(total, h.Literal(1L)), HandBuiltRefinements.Evaluate(compound),
            HandBuiltRefinements.Need(total, h.Between(h.Int, 1L, 10L)));

        var findings = h.Built.Analyze(new RefinementAnalyzer(), body);

        if(bounded)
        {
            Assert.Empty(findings);
        }
        else
        {
            Assert.Equal("MIST0272", Assert.Single(findings).Number.Value);
        }
    }

    [Fact]
    public void ExactnessChecksEachNestedOperationBeforeKeepingTheOuterEquality()
    {
        var h = new HandBuiltRefinements();
        var x = HandBuiltRefinements.Local(h.Int, "x");
        var wrapped = h.Binary(x, BinaryOperatorKind.Add, h.Literal(1L), h.Int);
        var result = h.Binary(wrapped, BinaryOperatorKind.Subtract, x, h.Int);
        var body = HandBuiltModel.Block(HandBuiltRefinements.Need(result, h.Refine(h.Int, ComparisonKind.Equal, 1L)));

        Assert.Equal("MIST0272", Assert.Single(h.Built.Analyze(new RefinementAnalyzer(), body)).Number.Value);
    }

    [Fact]
    public void ASharedMutableMemberDoesNotReuseTheValueTheGuardRead()
    {
        var h = new HandBuiltRefinements();
        var owner = HandBuiltModel.Class("Shared");
        var field = new Field("count", h.Int, default, new MemberModifiers()) { DeclaringType = owner };
        var instance = HandBuiltRefinements.Local(owner, "shared");
        var read = new MemberAccessExpression(HandBuiltModel.Node(), instance, "count", h.Int, member: new FieldResult(field, owner, []));
        var body = HandBuiltModel.Block(HandBuiltRefinements.If(h.Binary(read, BinaryOperatorKind.GreaterThanOrEqual, h.Literal(0L)),
            HandBuiltRefinements.Need(read, h.Refine(h.Int, ComparisonKind.GreaterThanOrEqual, 0L))));

        Assert.Equal("MIST0272", Assert.Single(h.Built.Analyze(new RefinementAnalyzer(), body)).Number.Value);
    }

    [Fact]
    public void ReferenceCopiesShareTheSameStableMemberValue()
    {
        var h = new HandBuiltRefinements();
        var owner = HandBuiltModel.Class("Stable");
        var field = new Field("count", h.Int, default, new MemberModifiers { IsReadonly = true }) { DeclaringType = owner };
        var original = HandBuiltRefinements.Local(owner, "original");
        var alias = HandBuiltRefinements.Local(owner, "alias");
        var first = new MemberAccessExpression(HandBuiltModel.Node(), original, "count", h.Int, member: new FieldResult(field, owner, []));
        var second = new MemberAccessExpression(HandBuiltModel.Node(), alias, "count", h.Int, member: new FieldResult(field, owner, []));
        var body = HandBuiltModel.Block(HandBuiltRefinements.Give(alias, original),
            HandBuiltRefinements.If(h.Binary(first, BinaryOperatorKind.GreaterThanOrEqual, h.Literal(0L)),
                HandBuiltRefinements.Need(second, h.Refine(h.Int, ComparisonKind.GreaterThanOrEqual, 0L))));

        Assert.Empty(h.Built.Analyze(new RefinementAnalyzer(), body));
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ALoopUsesTheIntegralDomainOfItsDependentLength(bool fixedLength)
    {
        var h = new HandBuiltRefinements();
        var array = HandBuiltRefinements.Local(h.Sequence(), "items");
        var i = HandBuiltRefinements.Local(h.Int, "i");
        var original = h.Length(array);
        var length = new MemberAccessExpression(HandBuiltModel.Node(), array, "Length",
            fixedLength ? new LiftedType(h.Int, 3L) : new UnknownValueType(h.Int), member: original.Member);
        var body = HandBuiltModel.Block(HandBuiltRefinements.Give(i, h.Literal(0L)),
            new WhileStatement(h.Binary(i, BinaryOperatorKind.LessThan, length), HandBuiltModel.Block(
                HandBuiltRefinements.Evaluate(h.At(array, i)),
                HandBuiltRefinements.Evaluate(HandBuiltRefinements.Assign(i, h.Binary(i, BinaryOperatorKind.Add, h.Literal(1L), h.Int))))));

        Assert.Empty(h.Built.Analyze(new RefinementAnalyzer(), body));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ArithmeticUsesTheValueReadBeforeALaterOperandWritesTheHolder(bool compound)
    {
        var h = new HandBuiltRefinements();
        var x = HandBuiltRefinements.Local(h.Int, "x");
        var y = HandBuiltRefinements.Local(h.Int, "y");
        var write = HandBuiltRefinements.Assign(x, h.Literal(3L));
        Statement calculate = compound
            ? HandBuiltRefinements.Evaluate(new CompoundAssignmentExpression(HandBuiltModel.Node(), x, BinaryOperatorKind.Add, write, h.Int, null, IncrementForm.None))
            : HandBuiltRefinements.Give(y, h.Binary(x, BinaryOperatorKind.Add, write, h.Int));
        var body = HandBuiltModel.Block(HandBuiltRefinements.Give(x, h.Literal(5L)), calculate,
            HandBuiltRefinements.Need(compound ? x : y, h.Refine(h.Int, ComparisonKind.Equal, 8L)));

        Assert.Empty(h.Built.Analyze(new RefinementAnalyzer(), body));
    }

    [Fact]
    public void ALoopWithAnInnerJoinKeepsTheNoWrapBoundForItsIncrement()
    {
        var h = new HandBuiltRefinements();
        var array = HandBuiltRefinements.Local(h.Sequence(), "items");
        var i = HandBuiltRefinements.Local(h.Int, "i");
        var body = HandBuiltModel.Block(HandBuiltRefinements.Give(i, h.Literal(0L)),
            new WhileStatement(h.Binary(i, BinaryOperatorKind.LessThan, h.Length(array)), HandBuiltModel.Block(
                HandBuiltRefinements.If(h.Binary(i, BinaryOperatorKind.GreaterThan, h.Literal(0L)), HandBuiltRefinements.Evaluate(h.Call(h.Literal(1L), h.Int))),
                HandBuiltRefinements.Evaluate(h.At(array, i)),
                HandBuiltRefinements.Evaluate(HandBuiltRefinements.Assign(i, h.Binary(i, BinaryOperatorKind.Add, h.Literal(1L), h.Int))))));

        Assert.Empty(h.Built.Analyze(new RefinementAnalyzer(), body));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnInvalidInitializerDoesNotHideAnIndependentLaterRefusal(bool boolean)
    {
        var h = new HandBuiltRefinements();
        var target = boolean ? h.Refine(h.Bool, ComparisonKind.Equal, true, "Yes") : h.Refine(h.Int, ComparisonKind.GreaterThanOrEqual, 18L, "Adult");
        var body = HandBuiltModel.Block(HandBuiltRefinements.Need(boolean ? h.Literal(false) : h.Literal(7L), target),
            HandBuiltRefinements.Need(boolean ? h.Literal(false) : h.Literal(7L), target));

        Assert.Equal(2, h.Built.Analyze(new RefinementAnalyzer(), body).Count);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AParameterWhereClauseEntersWithItsSiblingParametersTypeFacts(bool bounded)
    {
        var h = new HandBuiltRefinements();
        var available = new Parameter("available", bounded ? h.Between(h.Int, 0L, 10L) : h.Int);
        var limit = new LocalVariable("available", available.Type) { Parameter = available };
        var neededType = h.Refine(h.Int, ComparisonKind.LessThanOrEqual, HandBuiltRefinements.Read(limit));
        var needed = new LocalVariable("needed", neededType) { Parameter = new Parameter("needed", neededType) };
        var body = HandBuiltModel.Block(HandBuiltRefinements.Need(HandBuiltRefinements.Read(needed), h.Refine(h.Int, ComparisonKind.LessThanOrEqual, 10L)));

        var findings = h.Built.Analyze(new RefinementAnalyzer(), body);

        if(bounded)
        {
            Assert.Empty(findings);
        }
        else
        {
            Assert.Equal("MIST0273", Assert.Single(findings).Number.Value);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ACallBindsMemberContractsToItsActualReceiver(bool thisInstance)
    {
        var h = new HandBuiltRefinements();
        var owner = HandBuiltModel.Class("Owner");
        var field = new Field("count", h.Int, default, new MemberModifiers()) { DeclaringType = owner };
        var own = new FieldReferenceExpression(HandBuiltModel.Node(), field);
        var target = h.Refine(h.Int, ComparisonKind.LessThanOrEqual, own, null);
        var method = new Method("Take", h.Int, [new Parameter("needed", target)], new MemberModifiers { IsReadonly = true }) { DeclaringType = owner };
        Expression instance = thisInstance ? new ThisExpression(HandBuiltModel.Node(), owner) : HandBuiltRefinements.Local(owner, "other");
        var receiver = new MemberAccessExpression(HandBuiltModel.Node(), instance, "Take", h.Int);
        var call = new InvocationExpression(HandBuiltModel.Node(), receiver, [h.Literal(7L)], h.Int, method, [target]);
        var body = HandBuiltModel.Block(HandBuiltRefinements.Evaluate(HandBuiltRefinements.Assign(own, h.Literal(10L))), HandBuiltRefinements.Evaluate(call));

        var findings = h.Built.Analyze(new RefinementAnalyzer(), body);

        if(thisInstance)
        {
            Assert.Empty(findings);
        }
        else
        {
            Assert.Equal("MIST0277", Assert.Single(findings).Number.Value);
        }
    }

    [Fact]
    public void UserOperatorEffectsPrecedeTheAssignmentOfItsPromisedResult()
    {
        var h = new HandBuiltRefinements();
        var owner = HandBuiltModel.Class("Owner");
        var field = new Field("count", h.Int, default, new MemberModifiers()) { DeclaringType = owner };
        var target = new FieldReferenceExpression(HandBuiltModel.Node(), field);
        var positive = h.Refine(h.Int, ComparisonKind.GreaterThanOrEqual, 0L);
        var operation = new Operator(OperatorKind.Plus, positive, [new Parameter("left", h.Int), new Parameter("right", h.Int)], new MemberModifiers { IsStatic = true });
        var compound = new CompoundAssignmentExpression(HandBuiltModel.Node(), target, BinaryOperatorKind.Add, h.Literal(1L), h.Int, operation, IncrementForm.None)
        { ResultType = positive };
        var body = HandBuiltModel.Block(HandBuiltRefinements.Evaluate(compound), HandBuiltRefinements.Need(target, positive));

        Assert.Empty(h.Built.Analyze(new RefinementAnalyzer(), body));
    }

    [Fact]
    public void APerVariableJoinPreservesSeparatedIntervalsUntilWidening()
    {
        var h = new HandBuiltRefinements();
        var value = HandBuiltRefinements.Local(h.Int, "value");
        var target = HandBuiltRefinements.RefinePattern(h.Int, new DisjunctionPattern(HandBuiltModel.Node(), h.Int,
            [h.Compare(h.Int, ComparisonKind.Equal, 1L), h.Compare(h.Int, ComparisonKind.Equal, 100L)]));
        var body = HandBuiltModel.Block(HandBuiltRefinements.Give(value, h.Literal(1L)),
            HandBuiltRefinements.If(HandBuiltRefinements.Local(h.Bool, "flag"), HandBuiltRefinements.Evaluate(HandBuiltRefinements.Assign(value, h.Literal(100L)))),
            HandBuiltRefinements.Need(value, target));

        Assert.Empty(h.Built.Analyze(new RefinementAnalyzer(), body));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OnlyProducedLocalValuesContributeTypeFacts(bool initialized)
    {
        var h = new HandBuiltRefinements();
        var impossible = h.Refine(h.Int, ComparisonKind.GreaterThan, (long)int.MaxValue, "Impossible");
        var local = HandBuiltRefinements.Local(impossible, "unproduced");
        List<Statement> statements = [new LocalDeclarationStatement(local.Local, initialized ? h.Literal(0L) : null)];
        statements.Add(initialized ? HandBuiltRefinements.Evaluate(local) : HandBuiltRefinements.Need(h.Literal(0L), h.Refine(h.Int, ComparisonKind.GreaterThan, 0L)));

        Assert.Equal("MIST0271", Assert.Single(h.Built.Analyze(new RefinementAnalyzer(), HandBuiltModel.Block([.. statements]))).Number.Value);
    }

    [Fact]
    public void ANestedBodyIsJudgedWhenItsParentHasNoRefinementSites()
    {
        var h = new HandBuiltRefinements();
        var nested = HandBuiltModel.Block(HandBuiltRefinements.Need(h.Literal(7L), h.Refine(h.Int, ComparisonKind.GreaterThanOrEqual, 18L)));
        var lambda = new LambdaExpression(HandBuiltModel.Node(), [], null, nested, false, h.Int);

        Assert.Equal("MIST0271", Assert.Single(h.Built.Analyze(new RefinementAnalyzer(), HandBuiltModel.Block(HandBuiltRefinements.Evaluate(lambda)))).Number.Value);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ShowProvesTheIndexFromAThreeValueWhereClauseAndTheGuard(bool guarded)
    {
        var h = new HandBuiltRefinements();

        var (body, show) = Show(h, guarded);

        var findings = h.Built.Analyze(new RefinementAnalyzer(), body, member: show);

        if(guarded)
        {
            Assert.Empty(findings);
        }
        else
        {
            var finding = Assert.Single(findings);
            Assert.Equal("MIST0275", finding.Number.Value);
            Assert.Equal("Index 'start' is not proven within the bounds of 'items', which needs >= 0 and < Length (fails when start == items.Length and items.Length >= 0).", finding.Message);
        }
    }

    [Fact]
    public void ShowUnderAOneFactBudgetIsRefusedAsUnfinished()
    {
        var h = new HandBuiltRefinements();
        var (body, show) = Show(h, guarded: true);

        var finding = Assert.Single(h.Built.Analyze(new RefinementAnalyzer(new Budget(1)), body, member: show));

        Assert.Equal("MIST0485", finding.Number.Value);
        Assert.StartsWith("Could not finish proving '>= 0 and < Length' for 'start' within the compiler's limit", finding.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, "(fails when capacity <= -1)")]
    [InlineData(false, "(fails when used >= capacity * 2 + 1)")]
    public void ReserveWithoutANonnegativeCapacityStatesTheFailingCase(bool exact, string failing)
    {
        var h = new HandBuiltRefinements();
        var used = HandBuiltRefinements.Local(h.Int, "used");
        var capacity = HandBuiltRefinements.Local(exact ? h.Between(h.Int, -1_000_000L, 1_000_000L, "Signed") : h.Int, "capacity");
        var available = new Parameter("available", h.Int);
        var limit = new LocalVariable("available", h.Int) { Parameter = available };
        var neededType = h.Refine(h.Int, ComparisonKind.LessThanOrEqual, HandBuiltRefinements.Read(limit), null);
        var reserve = new Method("Reserve", h.Int, [new Parameter("needed", neededType), available], new MemberModifiers { IsReadonly = true });
        var product = h.Binary(capacity, BinaryOperatorKind.Multiply, h.Literal(2L), h.Int);
        var call = new InvocationExpression(HandBuiltModel.Node(), h.Literal(0L), [used, product], h.Int, reserve, [neededType, h.Int]);
        var body = HandBuiltModel.Block(HandBuiltRefinements.If(h.Binary(used, BinaryOperatorKind.LessThanOrEqual, capacity), HandBuiltRefinements.Evaluate(call)));

        var finding = Assert.Single(h.Built.Analyze(new RefinementAnalyzer(), body));

        Assert.Equal("MIST0277", finding.Number.Value);
        Assert.Equal($"Argument 'used' is not proven to satisfy the refinement constraint '<= available' on parameter 'needed' {failing}.", finding.Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnIndexerAccessorSeedsAPositiveCountsWhereClauseAtEntry(bool indexer)
    {
        var h = new HandBuiltRefinements();
        var span = h.Sequence("Span");
        var zeroOrPositive = h.Refine(h.Int, ComparisonKind.GreaterThanOrEqual, 0L, "ZeroOrPositiveInt");
        var positive = h.Refine(h.Int, ComparisonKind.GreaterThanOrEqual, 1L, "PositiveInt");
        var itemsParameter = new Parameter("items", span);
        var startParameter = new Parameter("start", zeroOrPositive);
        var items = new LocalVariable("items", span) { Parameter = itemsParameter };
        var start = new LocalVariable("start", zeroOrPositive) { Parameter = startParameter };
        var operand = h.Binary(h.Length(HandBuiltRefinements.Read(items)), BinaryOperatorKind.Subtract, HandBuiltRefinements.Read(start), h.Int);
        var countParameter = new Parameter("count", h.Refine(positive, ComparisonKind.LessThanOrEqual, operand, null));
        var body = HandBuiltModel.Block(HandBuiltRefinements.Evaluate(h.At(HandBuiltRefinements.Read(items), HandBuiltRefinements.Read(start))));
        List<Parameter> parameters = [itemsParameter, startParameter, countParameter];
        object member = indexer
            ? new Indexer(h.Int, parameters, new MemberModifiers())
            : new Method("Show", h.Int, parameters, new MemberModifiers()) { Body = body };

        Assert.Empty(h.Built.Analyze(new RefinementAnalyzer(), body, member: member));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AStablePropertyInAWhereClauseOperandIsReadAtEntry(bool counted)
    {
        var h = new HandBuiltRefinements();
        var bounded = h.Between(h.Int, 0L, 1_000_000L, "Bounded");
        var owner = h.Built.Type("Owner");
        var property = new Property("Limit", bounded, new MemberModifiers()) { DeclaringType = owner, Getter = new PropertyAccessor { IsAuto = true } };
        var limit = new PropertyReferenceExpression(HandBuiltModel.Node(), property);
        var startParameter = new Parameter("start", bounded);
        var start = new LocalVariable("start", bounded) { Parameter = startParameter };
        var positive = h.Refine(h.Int, ComparisonKind.GreaterThanOrEqual, 1L, "Positive");
        var countParameter = new Parameter("count", h.Refine(positive, ComparisonKind.LessThanOrEqual, h.Binary(limit, BinaryOperatorKind.Subtract, HandBuiltRefinements.Read(start), h.Int), null));
        var body = HandBuiltModel.Block(HandBuiltRefinements.Need(HandBuiltRefinements.Read(start), h.Refine(h.Int, ComparisonKind.LessThan, limit, null)));
        var use = new Method("Use", h.Int, counted ? [startParameter, countParameter] : [startParameter], new MemberModifiers()) { Body = body };

        var findings = h.Built.Analyze(new RefinementAnalyzer(), body, owner: owner, member: use);

        if(counted)
        {
            Assert.Empty(findings);
        }
        else
        {
            var finding = Assert.Single(findings);
            Assert.Equal("MIST0273", finding.Number.Value);
            Assert.EndsWith("(fails when start >= Limit).", finding.Message, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void APropertyReachedThroughANamedReceiverInAWhereClauseOperandIsReadAtEntry(bool sameReceiver)
    {
        var h = new HandBuiltRefinements();
        var bounded = h.Between(h.Int, 0L, 1_000_000L, "Bounded");
        var owner = h.Built.Type("Owner");
        var property = new Property("Limit", bounded, new MemberModifiers()) { DeclaringType = owner, Getter = new PropertyAccessor { IsAuto = true } };
        var ownerParameter = new Parameter("owner", owner);
        var otherParameter = new Parameter("other", owner);
        var ownerRead = HandBuiltRefinements.Read(new LocalVariable("owner", owner) { Parameter = ownerParameter });
        var otherRead = HandBuiltRefinements.Read(new LocalVariable("other", owner) { Parameter = otherParameter });
        var startParameter = new Parameter("start", bounded);
        var start = HandBuiltRefinements.Read(new LocalVariable("start", bounded) { Parameter = startParameter });
        var positive = h.Refine(h.Int, ComparisonKind.GreaterThanOrEqual, 1L, "Positive");
        var countType = h.Refine(positive, ComparisonKind.LessThanOrEqual, h.Binary(FactReading.Through(ownerRead, property), BinaryOperatorKind.Subtract, start, h.Int), null);
        var countParameter = new Parameter("count", countType);
        var count = HandBuiltRefinements.Read(new LocalVariable("count", countType) { Parameter = countParameter });
        var guarded = FactReading.Through(sameReceiver ? ownerRead : otherRead, property);
        var body = HandBuiltModel.Block(HandBuiltRefinements.If(h.Binary(guarded, BinaryOperatorKind.LessThanOrEqual, h.Literal(100L)),
            HandBuiltRefinements.Need(h.Binary(start, BinaryOperatorKind.Add, count, h.Int), h.Refine(h.Int, ComparisonKind.LessThanOrEqual, 100L))));
        var use = new Method("Use", h.Int, [ownerParameter, otherParameter, startParameter, countParameter], new MemberModifiers()) { Body = body };

        var findings = h.Built.Analyze(new RefinementAnalyzer(), body, owner: owner, member: use);

        if(sameReceiver)
        {
            Assert.Empty(findings);
        }
        else
        {
            var finding = Assert.Single(findings);
            Assert.Equal("MIST0272", finding.Number.Value);
            Assert.EndsWith("(fails when start >= -count + 101 and start <= -count + 1000000): narrow the value with a pattern first.", finding.Message, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ATargetNamingAReceiversPropertyIsProvenByAGuardOnThatReceiver(bool sameReceiver)
    {
        var h = new HandBuiltRefinements();
        var bounded = h.Between(h.Int, 0L, 1_000_000L, "Bounded");
        var owner = h.Built.Type("Owner");
        var property = new Property("Limit", bounded, new MemberModifiers()) { DeclaringType = owner, Getter = new PropertyAccessor { IsAuto = true } };
        var ownerRead = HandBuiltRefinements.Read(new LocalVariable("owner", owner) { Parameter = new Parameter("owner", owner) });
        var other = HandBuiltRefinements.Local(owner, "other");
        var x = HandBuiltRefinements.Local(h.Int, "x");
        var target = h.Refine(h.Int, ComparisonKind.LessThanOrEqual, h.Binary(FactReading.Through(ownerRead, property), BinaryOperatorKind.Subtract, h.Literal(1L), h.Int), null);
        var body = HandBuiltModel.Block(HandBuiltRefinements.If(h.Binary(x, BinaryOperatorKind.LessThan, FactReading.Through(sameReceiver ? ownerRead : other, property)),
            HandBuiltRefinements.Need(x, target)));

        var findings = h.Built.Analyze(new RefinementAnalyzer(), body, owner: owner);

        if(sameReceiver)
        {
            Assert.Empty(findings);
        }
        else
        {
            Assert.Equal("MIST0272", Assert.Single(findings).Number.Value);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ACallBindsAWhereClausesNamedReceiverToItsArgument(bool sameReceiver)
    {
        var h = new HandBuiltRefinements();
        var bounded = h.Between(h.Int, 0L, 1_000_000L, "Bounded");
        var owner = h.Built.Type("Owner");
        var property = new Property("Limit", bounded, new MemberModifiers()) { DeclaringType = owner, Getter = new PropertyAccessor { IsAuto = true } };
        var ownerParameter = new Parameter("owner", owner);
        var startParameter = new Parameter("start", bounded);
        var start = new LocalVariable("start", bounded) { Parameter = startParameter };
        var ownerLocal = new LocalVariable("owner", owner) { Parameter = ownerParameter };
        var countType = h.Refine(h.Int, ComparisonKind.LessThanOrEqual, h.Binary(FactReading.Through(HandBuiltRefinements.Read(ownerLocal), property), BinaryOperatorKind.Subtract, HandBuiltRefinements.Read(start), h.Int), null);
        var use = new Method("Use", h.Int, [ownerParameter, startParameter, new Parameter("count", countType)], new MemberModifiers { IsReadonly = true });
        var o = HandBuiltRefinements.Local(owner, "o");
        var p = HandBuiltRefinements.Local(owner, "p");
        var s = HandBuiltRefinements.Local(bounded, "s");
        var c = HandBuiltRefinements.Local(bounded, "c");
        var call = new InvocationExpression(HandBuiltModel.Node(), h.Literal(0L), [sameReceiver ? o : p, s, c], h.Int, use, [owner, bounded, countType]);
        var body = HandBuiltModel.Block(HandBuiltRefinements.If(
            h.Binary(h.Binary(s, BinaryOperatorKind.Add, c, h.Int), BinaryOperatorKind.LessThanOrEqual, FactReading.Through(o, property)), HandBuiltRefinements.Evaluate(call)));

        var findings = h.Built.Analyze(new RefinementAnalyzer(), body, owner: owner);

        if(sameReceiver)
        {
            Assert.Empty(findings);
        }
        else
        {
            Assert.Equal("MIST0277", Assert.Single(findings).Number.Value);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AUnionWithAnUnfinishedConstituentAndNoProofIsRefusedAsUnfinished(bool unfinishedFirst)
    {
        var h = new HandBuiltRefinements();
        var ten = h.Refine(h.Int, ComparisonKind.GreaterThanOrEqual, 10L, "Ten");
        var belowY = h.Refine(h.Int, ComparisonKind.LessThanOrEqual, HandBuiltRefinements.Local(h.Int, "y"), "BelowY");
        var body = HandBuiltModel.Block(HandBuiltRefinements.Need(HandBuiltRefinements.Local(h.Int, "x"), new UnionType(unfinishedFirst ? [belowY, ten] : [ten, belowY])));

        var finding = Assert.Single(h.Built.Analyze(new RefinementAnalyzer(new Budget(3)), body));

        Assert.Equal("MIST0485", finding.Number.Value);
        Assert.StartsWith("Could not finish proving '<= y' for 'x'", finding.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0L, true)]
    [InlineData(1L, false)]
    public void AnEqualityOverAnExpressionIsProvenByAnExactGuard(long offset, bool admitted)
    {
        var h = new HandBuiltRefinements();
        var bounded = h.Between(h.Int, -100L, 100L, "Bounded");
        var x = HandBuiltRefinements.Local(h.Int, "x");
        var sum = h.Binary(HandBuiltRefinements.Local(bounded, "a"), BinaryOperatorKind.Add, HandBuiltRefinements.Local(bounded, "b"), h.Int);
        var guard = h.Binary(x, BinaryOperatorKind.Equal, h.Binary(sum, BinaryOperatorKind.Add, h.Literal(offset), h.Int));
        var body = HandBuiltModel.Block(HandBuiltRefinements.If(guard, HandBuiltRefinements.Need(x, h.Refine(h.Int, ComparisonKind.Equal, sum, null))));

        var findings = h.Built.Analyze(new RefinementAnalyzer(), body);

        if(admitted)
        {
            Assert.Empty(findings);
        }
        else
        {
            var finding = Assert.Single(findings);
            Assert.Equal("MIST0272", finding.Number.Value);
            Assert.Contains("(fails when", finding.Message, StringComparison.Ordinal);
        }
    }

    private static (Block Body, Method Show) Show(HandBuiltRefinements h, bool guarded)
    {
        var span = h.Sequence("Span");
        var zeroOrPositive = h.Refine(h.Int, ComparisonKind.GreaterThanOrEqual, 0L, "ZeroOrPositiveInt");
        var itemsParameter = new Parameter("items", span);
        var startParameter = new Parameter("start", zeroOrPositive);
        var operand = h.Binary(h.Length(HandBuiltRefinements.Read(new LocalVariable("items", span) { Parameter = itemsParameter })), BinaryOperatorKind.Subtract,
            HandBuiltRefinements.Read(new LocalVariable("start", zeroOrPositive) { Parameter = startParameter }), h.Int);
        var countType = h.Refine(zeroOrPositive, ComparisonKind.LessThanOrEqual, operand, null);
        var countParameter = new Parameter("count", countType);
        var count = new LocalVariable("count", countType) { Parameter = countParameter };
        var items = new LocalVariable("items", span) { Parameter = itemsParameter };
        var start = new LocalVariable("start", zeroOrPositive) { Parameter = startParameter };
        var read = HandBuiltRefinements.Evaluate(h.At(HandBuiltRefinements.Read(items), HandBuiltRefinements.Read(start)));

        var show = new Method("Show", h.Int, [itemsParameter, startParameter, countParameter], new MemberModifiers());

        return (guarded
            ? HandBuiltModel.Block(HandBuiltRefinements.If(h.Binary(HandBuiltRefinements.Read(count), BinaryOperatorKind.GreaterThanOrEqual, h.Literal(1L)), read))
            : HandBuiltModel.Block(read), show);
    }
}