using Mist.ProgramAnalysis.Facts;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class FactReadingDecisionTests
{
    private readonly FlowGraphs graphs = new();
    private readonly HandBuiltRefinements h = new();
    private readonly FactReading reading;

    public FactReadingDecisionTests()
    {
        reading = new FactReading(graphs);
    }

    [Fact]
    public void ACloneReadsAsItsSource()
    {
        var state = FactState.Empty;
        var source = HandBuiltRefinements.Local(h.Int, "x");

        var read = reading.Read(ref state, source);
        var cloned = reading.Read(ref state, new CloneExpression(HandBuiltModel.Node(), source));

        Assert.Equal(read, cloned);
    }

    [Theory]
    [InlineData(0L, 10L, true)]
    [InlineData(0L, null, false)]
    [InlineData(null, 10L, false)]
    public void AnOperatorlessIntegralConversionKeepsItsOperandOnlyWhenTheOperandFitsTheTarget(long? low, long? high, bool kept)
    {
        var state = FactState.Empty;
        var wide = h.Built.Type("Int64");
        var held = (low, high) switch
        {
            ({ } from, { } to) => h.Between(wide, from, to),
            ({ } from, null) => h.Refine(wide, ComparisonKind.GreaterThanOrEqual, from),
            _ => h.Refine(wide, ComparisonKind.LessThanOrEqual, high!.Value),
        };
        var operand = HandBuiltRefinements.Local(held, "wide");
        var conversion = new ImplicitConversionExpression(HandBuiltModel.Node(), operand, h.Int, []);

        var before = reading.Read(ref state, operand);
        var converted = reading.Read(ref state, conversion);

        Assert.Null(conversion.Operator);
        Assert.Equal(kept, converted.Equals(before));
        if(!kept)
        {
            Assert.Same(h.Int, Assert.Single(converted.Variables).Type);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ANegationKeepsTheNegatedTermOnlyWhenItCannotOverflow(bool bounded)
    {
        var state = FactState.Empty;
        var operand = HandBuiltRefinements.Local(bounded ? h.Between(h.Int, 0L, 10L) : h.Int, "x");
        var negation = new UnaryExpression(HandBuiltModel.Node(), UnaryOperatorKind.Negate, operand, h.Int);

        var read = reading.Read(ref state, operand);
        var negated = reading.Read(ref state, negation);

        Assert.Equal(bounded, negated.Equals(read.Scale(-1)));
        if(!bounded)
        {
            Assert.DoesNotContain(Assert.Single(read.Variables), negated.Variables);
        }
    }

    [Theory]
    [InlineData("real negation")]
    [InlineData("real sum")]
    [InlineData("real call")]
    [InlineData("integral sum")]
    public void AValueADeclaredMemberProducesIsGivenItsRefinedResultTypesFacts(string produced)
    {
        var state = FactState.Empty;
        var real = produced != "integral sum";
        var operand = real ? h.Double : h.Int;
        var result = real ? h.Refine(h.Double, ComparisonKind.GreaterThanOrEqual, 0.0, "NonNegative") : h.Refine(h.Int, ComparisonKind.GreaterThanOrEqual, 0L, "NonNegative");
        var modifiers = new MemberModifiers { IsStatic = true };
        Expression value = produced switch
        {
            "real negation" => new UnaryExpression(HandBuiltModel.Node(), UnaryOperatorKind.Negate, HandBuiltRefinements.Local(operand, "a"), result)
            {
                Operator = new Operator(OperatorKind.Minus, result, [new Parameter("a", operand)], modifiers),
            },
            "real call" => new InvocationExpression(HandBuiltModel.Node(), h.Literal(0L), [], result, new Method("Measure", result, [], modifiers), []),
            _ => new BinaryExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(operand, "a"), BinaryOperatorKind.Add, HandBuiltRefinements.Local(operand, "b"), result)
            {
                Operator = new Operator(OperatorKind.Plus, result, [new Parameter("a", operand), new Parameter("b", operand)], modifiers),
            },
        };

        var read = reading.Read(ref state, value);

        Assert.True(Proves(state, real ? RealFacts.Compare(read, ComparisonKind.LessThan, new Term(0)) : new Fact(read.Add(new Term(1)))));
    }

    [Fact]
    public void ABoundNamingACapturedParameterReadsItsLocalAsCurrentlyBound()
    {
        var state = FactState.Empty;
        var parameter = new Parameter("n", h.Int);
        var local = new LocalVariable("n", h.Int) { Parameter = parameter };
        var entry = reading.Read(ref state, HandBuiltRefinements.Read(local));
        var current = graphs.FactValues.Create(h.Int, "n", HandBuiltModel.Node());
        state = state with { Bindings = state.Bindings.Set(local, current) };

        var bound = reading.Symbol(ref state, new SymbolicBound("n", ComparisonKind.LessThanOrEqual) { Named = parameter });

        Assert.Equal(new Term(current), bound);
        Assert.NotEqual(entry, bound);
    }

    [Fact]
    public void ABoundNamingAnUncapturedParameterSuppliesOneValueWithItsOwnBounds()
    {
        var state = FactState.Empty;
        var limit = new Parameter("limit", h.Int);
        var limited = h.Refine(h.Int, ComparisonKind.LessThanOrEqual, HandBuiltRefinements.Read(new LocalVariable("limit", h.Int) { Parameter = limit }), null);
        var count = new Parameter("count", limited);
        var named = new SymbolicBound("count", ComparisonKind.Equal) { Named = count };

        var first = Assert.IsType<Term>(reading.Symbol(ref state, named));
        var facts = state.Bag.Common.Length;
        var second = reading.Symbol(ref state, named);
        var limitTerm = Assert.IsType<Term>(reading.Symbol(ref state, new SymbolicBound("limit", ComparisonKind.Equal) { Named = limit }));

        Assert.Equal(first, second);
        Assert.Equal(facts, state.Bag.Common.Length);
        Assert.Equal("count", Assert.Single(first.Variables).DisplayName);
        Assert.True(Proves(state, new Fact(limitTerm.Subtract(first).Add(new Term(1)))));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AMemberBoundWithAReceiverIsReadThroughThatReceiver(bool property)
    {
        var state = FactState.Empty;
        var owner = h.Built.Type("Owner");
        var (member, found) = Member(owner, "Limit", h.Int, property, isStatic: false);
        var receiver = new LocalVariable("owner", owner) { Parameter = new Parameter("owner", owner) };
        var limitRead = new MemberAccessExpression(HandBuiltModel.Node(), HandBuiltRefinements.Read(receiver), "Limit", h.Int, member: found);
        var bounded = h.Refine(h.Int, ComparisonKind.LessThanOrEqual, limitRead, null);
        var bound = Assert.Single(Assert.IsType<Requirement>(Requirement.OfType(bounded)).Bounds);

        var count = reading.Read(ref state, HandBuiltRefinements.Local(bounded, "count"));
        var limit = reading.Read(ref state, new MemberAccessExpression(HandBuiltModel.Node(), HandBuiltRefinements.Read(receiver), "Limit", h.Int, member: found));

        Assert.Same(member, bound.Member);
        Assert.Same(receiver, bound.Receiver);
        Assert.Equal("owner.Limit", Assert.Single(limit.Variables).DisplayName);
        Assert.True(Proves(state, new Fact(limit.Subtract(count).Add(new Term(1)))));
    }

    [Theory]
    [InlineData(false, false, true, true)]
    [InlineData(false, true, true, false)]
    [InlineData(false, false, false, false)]
    [InlineData(true, false, true, true)]
    [InlineData(true, true, true, false)]
    [InlineData(true, false, false, false)]
    public void AMemberBoundWithoutAReceiverReadsAnInstanceMemberThroughTheInstanceAndAStaticOneDirectly(bool property, bool isStatic, bool withInstance, bool through)
    {
        var state = FactState.Empty;
        var owner = h.Built.Type("Owner");
        var (member, found) = Member(owner, "Limit", h.Int, property, isStatic);
        var instance = HandBuiltRefinements.Local(owner, "owner");
        var direct = reading.Read(ref state, property ? new PropertyReferenceExpression(HandBuiltModel.Node(), (Property)member) : new FieldReferenceExpression(HandBuiltModel.Node(), (Field)member));
        var reached = reading.Read(ref state, new MemberAccessExpression(HandBuiltModel.Node(), instance, "Limit", h.Int, member: found));

        var bound = reading.Symbol(ref state, new SymbolicBound("Limit", ComparisonKind.LessThanOrEqual, member), withInstance ? instance : null);

        Assert.NotEqual(direct, reached);
        Assert.Equal(through ? reached : direct, bound);
    }

    [Fact]
    public void ADependentParametersRefinementIsAddedOnceWhenItsBoundIsFirstRead()
    {
        var state = FactState.Empty;
        var upper = Dependent("M");
        var size = Dependent("N", new ConjunctionPattern(HandBuiltModel.Node(), h.Int,
            [h.Compare(h.Int, ComparisonKind.GreaterThanOrEqual, 0L), h.Compare(h.Int, ComparisonKind.LessThanOrEqual, new TypeReferenceExpression(HandBuiltModel.Node(), upper))]));
        var named = new SymbolicBound("N", ComparisonKind.Equal) { Named = size };

        var first = Assert.IsType<Term>(reading.Symbol(ref state, named));
        var facts = state.Bag.Common.Length;
        var second = reading.Symbol(ref state, named);
        var limit = Assert.IsType<Term>(reading.Symbol(ref state, new SymbolicBound("M", ComparisonKind.Equal) { Named = upper }));

        Assert.Equal(first, second);
        Assert.Equal(facts, state.Bag.Common.Length);
        Assert.True(Proves(state, new Fact(first.Add(new Term(1)))));
        Assert.True(Proves(state, new Fact(limit.Subtract(first).Add(new Term(1)))));
    }

    [Fact]
    public void ADependentParametersValueReadAfterItsBoundIsTheBoundsValue()
    {
        var state = FactState.Empty;
        var size = Dependent("N", h.Compare(h.Int, ComparisonKind.GreaterThanOrEqual, 0L));

        var bound = Assert.IsType<Term>(reading.Symbol(ref state, new SymbolicBound("N", ComparisonKind.Equal) { Named = size }));
        var read = reading.Read(ref state, new TypeReferenceExpression(HandBuiltModel.Node(), size));

        Assert.Equal(bound, read);
        Assert.True(Proves(state, new Fact(read.Add(new Term(1)))));
    }

    [Fact]
    public void ABoundNamingNothingReadableIsSkippedAndTheNextBoundStillApplies()
    {
        var state = FactState.Empty;
        var unbound = Dependent("T");
        unbound.Domain = null;
        var limit = new Parameter("limit", h.Int);
        var limitLocal = new LocalVariable("limit", h.Int) { Parameter = limit };
        var type = HandBuiltRefinements.RefinePattern(h.Int, new ConjunctionPattern(HandBuiltModel.Node(), h.Int,
            [h.Compare(h.Int, ComparisonKind.LessThanOrEqual, new TypeReferenceExpression(HandBuiltModel.Node(), unbound)),
                h.Compare(h.Int, ComparisonKind.LessThanOrEqual, HandBuiltRefinements.Read(limitLocal))]));
        var bounds = Assert.IsType<Requirement>(Requirement.OfType(type)).Bounds;

        var count = reading.Read(ref state, HandBuiltRefinements.Local(type, "count"));
        var limitTerm = reading.Read(ref state, HandBuiltRefinements.Read(limitLocal));

        Assert.Equal(2, bounds.Length);
        Assert.Null(reading.Symbol(ref state, bounds[0]));
        Assert.True(Proves(state, new Fact(limitTerm.Subtract(count).Add(new Term(1)))));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void ARealBoundRecordsAFactOnlyWhenItNamesAValueRatherThanAnExpression(bool expression, bool recorded)
    {
        var state = FactState.Empty;
        var limitLocal = new LocalVariable("limit", h.Double) { Parameter = new Parameter("limit", h.Double) };
        var limitBound = expression
            ? h.Binary(HandBuiltRefinements.Read(limitLocal), BinaryOperatorKind.Add, h.Literal(0L, h.Double), h.Double)
            : HandBuiltRefinements.Read(limitLocal);
        var type = h.Refine(h.Double, ComparisonKind.LessThanOrEqual, limitBound, null);

        var value = reading.Read(ref state, HandBuiltRefinements.Local(type, "x"));
        var limit = reading.Read(ref state, HandBuiltRefinements.Read(limitLocal));

        Assert.Equal(expression, Assert.Single(Assert.IsType<Requirement>(Requirement.OfReal(type)).Bounds).Operand is not null);
        Assert.Equal(recorded, Proves(state, RealFacts.Compare(value, ComparisonKind.GreaterThan, limit)));
    }

    private TypeParameter Dependent(string name, Pattern? refinement = null)
    {
        var declaring = HandBuiltModel.Class("Holder");
        return new TypeParameter(name, 0, declaring.Scope, declaring) { IsDependent = true, Domain = h.Built.Type("Int32"), Refinement = refinement };
    }

    private static (object Member, LookupResult Found) Member(IMistType owner, string name, IMistType type, bool property, bool isStatic)
    {
        var declaring = (MemberType)owner;
        if(property)
        {
            var declared = new Property(name, type, new MemberModifiers { IsStatic = isStatic }) { DeclaringType = declaring, Getter = new PropertyAccessor { IsAuto = true } };
            return (declared, new PropertyResult(declared, owner, []));
        }

        var field = new Field(name, type, default, new MemberModifiers { IsReadonly = true, IsStatic = isStatic }) { DeclaringType = declaring };
        return (field, new FieldResult(field, owner, []));
    }

    private static bool Proves(FactState state, Fact denied)
    {
        return Chain.Prove(state.Bag, [new Alternative([denied])], denied.Term.Variables.ToHashSet()) is Proven;
    }
}