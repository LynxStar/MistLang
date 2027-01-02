using System.Reflection;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Construction;

public sealed class ScopedOperandFactsTests
{
    [Fact]
    [Trait("Tier", "1")]
    public void OnlyTheSelectedAssemblyProvidesTheDecisionAndItsSiteContract()
    {
        var target = typeof(ScopedOperandFactsTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;
        foreach(var type in new[] { typeof(ScopedOperandFacts), typeof(IOperandSite) })
        {
            Assert.Equal(target, type.Assembly.GetName().Name);
            Assert.Equal(target == "Mist.Core", typeof(OperandFacts).Assembly.GetType(type.FullName!) is not null);
        }
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(OperatorKind.EqualEqual, true)]
    [InlineData(OperatorKind.NotEqual, true)]
    [InlineData(OperatorKind.LessThan, true)]
    [InlineData(OperatorKind.LessThanOrEqual, true)]
    [InlineData(OperatorKind.GreaterThan, true)]
    [InlineData(OperatorKind.GreaterThanOrEqual, true)]
    [InlineData(OperatorKind.LogicalOr, false)]
    public void OnlyComparisonsAdmitASingleGuard(OperatorKind kind, bool expected)
    {
        Assert.Equal(expected, ScopedOperandFacts.Comparison(kind));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ABarrierStopsOnlyOuterIntegerFactsAndHeldReadsEachBodyOnDemand()
    {
        var root = new BodyScope(new Scope(null));
        var middle = new BodyScope(new Scope(root));
        var inner = new BodyScope(middle);
        var context = new BindingContext(inner, null);
        var numeric = new ClassType("Decimal", "Standard", root, null, null);
        var local = new LocalVariable("x", numeric);
        var shadow = new LocalVariable("x", numeric);
        context.ArithmeticFacts.Set((root, local), Admitted.Exactly(1));
        context.ArithmeticFacts.Set((middle, local), Admitted.Everything);
        context.ArithmeticFacts.Set((inner, local), Admitted.AtLeast(2));
        var start = new Scope(inner);
        Assert.Equal(Admitted.AtLeast(2), OperandFacts.FactFor(context, start, local));
        Assert.True(OperandFacts.FactFor(context, start, shadow).IsEverything);

        using var held = DecimalOperandFacts.Held(context, start, local).GetEnumerator();
        context.DecimalFacts.Set((middle, local), RealSet.Everything(RealKind.Decimal));
        Assert.True(held.MoveNext());
        var exact = RealSet.Exactly(RealKind.Decimal, new LiteralValue(3m, "Standard.Decimal"))!;
        context.DecimalFacts.Set((root, local), exact);
        Assert.True(held.MoveNext());
        Assert.Same(exact, held.Current);
        Assert.False(held.MoveNext());
        Assert.Equal(exact, DecimalOperandFacts.For(context, start, Read(local)));
        Assert.Empty(DecimalOperandFacts.Held(context, start, shadow));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(long.MinValue)]
    [InlineData(long.MaxValue)]
    [InlineData(ulong.MaxValue)]
    public void ExactConstantsSurviveBeyondTheSignedIntervalDomain(object number)
    {
        var context = Context();
        var numeric = new ClassType(number is ulong ? "UInt64" : "Int64", "Standard", context.Scope, null, null);
        var local = new LocalVariable("x", numeric);
        var literal = HandBuiltModel.Literal(numeric, number);
        OperandFacts.Declared(context, context.Scope, local, literal);
        var expected = number is ulong wide ? (Int128)wide : (long)number;
        Assert.Equal(expected, IntegerOperandValue.Exact(context, context.Scope, Read(local)));
        var facts = OperandFacts.For(context, context.Scope, Read(local));
        Assert.Equal(number is long signed ? Admitted.Exactly(signed) : Admitted.Everything, facts);
        Assert.Equal((decimal)expected, DecimalArithmeticProof.Exact(DecimalOperandFacts.For(context, context.Scope, Read(local))));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    [InlineData(false, false, false)]
    public void IneligibleDeclarationsLeaveAllStoresEmpty(bool byRef, bool assigned, bool initialized)
    {
        var context = Context();
        var numeric = new ClassType("Decimal", "Standard", context.Scope, null, null);
        var local = new LocalVariable("x", numeric) { IsRef = byRef };
        if(assigned)
        {
            context.AssignedLocals = new HashSet<string> { local.Name };
        }

        var one = HandBuiltModel.Literal(new ClassType("Int32", "Standard", context.Scope, null, null), 1);
        OperandFacts.Declared(context, context.Scope, local, initialized ? one : null);
        Assert.False(context.ArithmeticFacts.TryGetValue((context.Scope, local), out _));
        Assert.False(context.DecimalFacts.TryGetValue((context.Scope, local), out _));
        Assert.False(context.IntegerConstants.TryGetValue(local, out _));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(true)]
    [InlineData(false)]
    public void OnlyATrueConjunctionCanUseTheLeftFactToMirrorTheRightGuardInATrial(bool holds)
    {
        var context = Context();
        var numeric = new ClassType("Int32", "Standard", context.Scope, null, null);
        var x = new LocalVariable("x", numeric);
        var y = new LocalVariable("y", numeric);
        context.ArithmeticFacts.Set((context.Scope, y), Admitted.AtMost(9));
        var trial = context.Fork(out _);
        var left = Binary(Read(x), BinaryOperatorKind.Equal, HandBuiltModel.Literal(numeric, 5));
        var right = Binary(Read(x), BinaryOperatorKind.LessThan, Read(y));
        OperandFacts.Learn(trial, trial.Scope, Binary(left, BinaryOperatorKind.LogicalAnd, right), holds);
        Assert.Equal(holds ? Admitted.Between(6, 9) : Admitted.AtMost(9), OperandFacts.FactFor(trial, trial.Scope, y));
        Assert.Equal(Admitted.AtMost(9), OperandFacts.FactFor(context, context.Scope, y));
        Assert.True(OperandFacts.FactFor(context, context.Scope, x).IsEverything);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(true, true, 2)]
    [InlineData(false, true, 2)]
    [InlineData(true, false, 2)]
    [InlineData(true, true, 0)]
    public void FalseInequalityRequiresAnExactIntrinsicCalculationAndComparison(bool calculation, bool comparison, int divisor)
    {
        var context = Context();
        var numeric = new ClassType("Decimal", "Standard", context.Scope, null, null);
        var x = new LocalVariable("x", numeric);
        var quotient = new BinaryExpression(HandBuiltModel.Node(), HandBuiltModel.Literal(numeric, 3m),
            BinaryOperatorKind.Divide, HandBuiltModel.Literal(numeric, (decimal)divisor), numeric)
        {
            Operator = new Operator(OperatorKind.Slash, numeric, [], new MemberModifiers { IsIntrinsic = calculation }),
        };
        var guard = new BinaryExpression(HandBuiltModel.Node(), quotient, BinaryOperatorKind.NotEqual, Read(x), numeric)
        {
            Operator = new Operator(OperatorKind.NotEqual, numeric, [], new MemberModifiers { IsIntrinsic = comparison }),
        };
        OperandFacts.Learn(context, context.Scope, guard, false);
        var values = DecimalOperandFacts.For(context, context.Scope, Read(x));
        Assert.Equal(calculation && comparison && divisor != 0 ? 1.5m : null, DecimalArithmeticProof.Exact(values));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(true)]
    [InlineData(false)]
    public void OnlyIntrinsicConversionsCarryAnIntegerPointIntoADecimalDeclaration(bool intrinsic)
    {
        var context = Context();
        var integer = new ClassType("Int32", "Standard", context.Scope, null, null);
        var numeric = new ClassType("Decimal", "Standard", context.Scope, null, null);
        var x = new LocalVariable("x", numeric);
        var cast = new CastOperator(numeric, new Parameter("n", integer), true, new MemberModifiers { IsIntrinsic = intrinsic });
        var conversion = new ImplicitConversionExpression(HandBuiltModel.Node(), HandBuiltModel.Literal(integer, 3),
            numeric, [new ConversionFunction(cast, integer, numeric)]);
        var trial = context.Fork(out _);
        OperandFacts.Declared(trial, trial.Scope, x, conversion);
        var held = Assert.Single(DecimalOperandFacts.Held(trial, trial.Scope, x));
        Assert.Equal(intrinsic ? 3m : null, DecimalArithmeticProof.Exact(held));
        Assert.Empty(DecimalOperandFacts.Held(context, context.Scope, x));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void DecimalLearningDoesNotRetryOnTheRightWhenTheLeftIsAlreadyALocal()
    {
        var context = Context();
        var numeric = new ClassType("Decimal", "Standard", context.Scope, null, null);
        var x = new LocalVariable("x", new LiftedType(numeric, 1m));
        var y = new LocalVariable("y", numeric);
        Assert.Equal(1m, DecimalArithmeticProof.Exact(DecimalOperandFacts.For(context, context.Scope, Read(x))));
        OperandFacts.Learn(context, context.Scope, Binary(Read(x), BinaryOperatorKind.GreaterThan, Read(y)), true);
        Assert.Empty(DecimalOperandFacts.Held(context, context.Scope, y));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AssignedNamesBlockHeldFactsButKeepTheDeclaredIntegerSet()
    {
        var context = Context();
        var numeric = new ClassType("Int32", "Standard", context.Scope, null, null);
        var x = new LocalVariable("x", new LiftedType(numeric, 4));
        context.AssignedLocals = new HashSet<string> { x.Name };
        context.ArithmeticFacts.Set((context.Scope, x), Admitted.Exactly(7));
        Assert.Equal(Admitted.Exactly(4), OperandFacts.For(context, context.Scope, Read(x)));
    }

    private static BindingContext Context()
    {
        return new BindingContext(new BodyScope(new Scope(null)), null);
    }

    private static LocalReferenceExpression Read(LocalVariable local)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), local);
    }

    private static BinaryExpression Binary(Expression left, BinaryOperatorKind kind, Expression right)
    {
        return new BinaryExpression(HandBuiltModel.Node(), left, kind, right, left.Type);
    }
}