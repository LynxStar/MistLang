using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

/// <summary>
/// The decisions <see cref="CompoundAssignmentBinder"/> makes that <see cref="CompoundAssignmentBindingTests"/> does
/// not reach: the read/slot split over a `??=`-narrowed local, the one an increment adds, the type-parameter
/// increment, the proof-sensitive division and remainder helpers, and the target's write access. Each is held to
/// flow-sensitive-refinement-inference Requirement 8 (`x op= e` is `x = x op e`, `x++` is `x = x + one` with
/// `one` of `x`'s type), exceptions' division `Result` contract, or unknown-type's Write_To_T.
/// </summary>
[Trait("Tier", "2")]
public sealed class CompoundAssignmentBinderDecisionTests
{
    private readonly BindingFragments f = new();

    private ClassType Integer => f.Built.Type("Int32");

    [Theory]
    [InlineData("+=")]
    [InlineData("++")]
    public void ANarrowedLocalIsReadNarrowedAndWrittenAsDeclared(string spelling)
    {
        var optional = f.Built.Interner.GetOrCreateUnionType([Integer, f.Built.Type("Void")]);
        var local = Assert.IsType<LocalReferenceExpression>(f.Local("count", optional)).Local;
        f.Scope.Narrow(local, Integer);
        var written = spelling == "++"
            ? BindingFragments.Expression(BindingFragments.Identifier("count"), new IncrementSuffixPostfixSuffixNode { Operator = BindingFragments.Token("++") })
            : Assign(BindingFragments.Expression(BindingFragments.Identifier("count")), Number("2"), spelling);

        var compound = Assert.IsType<CompoundAssignmentExpression>(Bind(written));

        var slot = Assert.IsType<LocalReferenceExpression>(compound.Target);
        Assert.Same(local, slot.Local);
        Assert.False(slot.IsNarrowed);
        Assert.Same(optional, compound.Type);
        var read = Assert.IsType<LocalReferenceExpression>(compound.TargetRead);
        Assert.Same(local, read.Local);
        Assert.Same(Integer, read.Type);
        Assert.Same(Integer, compound.ResultType);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    // `count += default` is `count = count + default`, and `=` gives its value the declared slot's type
    // whatever a `??=` narrowed the reads to; so the target-typed `default` is the optional, not the narrowed
    // read, and the operator then finds no `Int32 + (Int32 | Void)`.
    [Fact]
    public void ANarrowedLocalsValueTakesTheDeclaredSlotAsItsContext()
    {
        var optional = f.Built.Interner.GetOrCreateUnionType([Integer, f.Built.Type("Void")]);
        var local = Assert.IsType<LocalReferenceExpression>(f.Local("count", optional)).Local;
        f.Scope.Narrow(local, Integer);
        var bare = BindingFragments.Expression(new DefaultLiteralExpressionPrimaryNode { DEFAULT = BindingFragments.Token("default") });

        var compound = Assert.IsType<CompoundAssignmentExpression>(
            Bind(Assign(BindingFragments.Expression(BindingFragments.Identifier("count")), bare, "+=")));

        var value = Assert.IsType<DefaultExpression>(compound.Value);
        Assert.True(value.IsTargetTyped);
        Assert.Same(optional, value.Type);
        Assert.Same(Integer, compound.TargetRead.Type);
        Assert.Same(ErrorType.Instance, compound.ResultType);
    }

    [Theory]
    [InlineData("UInt32", "UInt32")]
    [InlineData("Double", "Int32")]
    public void AnIncrementAddsAOneOfTheTargetsOwnIntegralType(string target, string one)
    {
        var type = f.Built.Type(target);
        _ = f.Local("count", type);

        var compound = Assert.IsType<CompoundAssignmentExpression>(Bind(BindingFragments.Expression(
            BindingFragments.Identifier("count"), new IncrementSuffixPostfixSuffixNode { Operator = BindingFragments.Token("++") })));

        var literal = Assert.IsType<LiteralExpression>(compound.Value);
        Assert.Same(f.Built.Type(one), literal.Type);
        Assert.Equal(1L, Convert.ToInt64(literal.Value, System.Globalization.CultureInfo.InvariantCulture));
        Assert.Same(type, compound.ResultType);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void ATypeParameterTargetIncrementsAsItsLongFormWould()
    {
        var parameter = new TypeParameter("T", 0, f.Scope, null);
        _ = f.Local("count", parameter);

        var compound = Assert.IsType<CompoundAssignmentExpression>(Bind(BindingFragments.Expression(
            BindingFragments.Identifier("count"), new IncrementSuffixPostfixSuffixNode { Operator = BindingFragments.Token("--") })));

        Assert.Equal(BinaryOperatorKind.Subtract, compound.OperatorKind);
        Assert.Same(parameter, compound.Type);
        Assert.Same(parameter, compound.ResultType);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void AnUnprovenDivisorMakesTheCompoundDivisionAResult()
    {
        var result = DivisionContracts();
        _ = f.Local("total", Integer);
        var divisor = Assert.IsType<LocalReferenceExpression>(f.Local("d", Integer)).Local;

        var compound = Assert.IsType<CompoundAssignmentExpression>(
            Bind(Assign(BindingFragments.Expression(BindingFragments.Identifier("total")), BindingFragments.Expression(BindingFragments.Identifier("d")), "/=")));

        Assert.Equal(BinaryOperatorKind.Divide, compound.OperatorKind);
        Assert.Same(Integer, compound.Type);
        Assert.Same(result, compound.ResultType);
        Assert.Same(divisor, Assert.IsType<LocalReferenceExpression>(compound.Value).Local);
        Assert.Null(compound.Operator);
        Assert.False(compound.GuardsRemainder);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData(-1L, true)]
    [InlineData(7L, false)]
    public void ANonzeroDivisorThatMayBeNegativeOneGuardsTheCompoundRemainder(long value, bool guarded)
    {
        _ = DivisionContracts();
        _ = f.Local("total", Integer);
        var divisor = Assert.IsType<LocalReferenceExpression>(f.Local("d", Integer)).Local;
        OperandFacts.Declared(f.Binding, f.Scope, divisor, HandBuiltModel.Literal(Integer, value));

        var compound = Assert.IsType<CompoundAssignmentExpression>(
            Bind(Assign(BindingFragments.Expression(BindingFragments.Identifier("total")), BindingFragments.Expression(BindingFragments.Identifier("d")), "%=")));

        Assert.Equal(BinaryOperatorKind.Modulo, compound.OperatorKind);
        Assert.Equal(guarded, compound.GuardsRemainder);
        Assert.Same(Integer, compound.ResultType);
        Assert.Same(divisor, Assert.IsType<LocalReferenceExpression>(compound.Value).Local);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void ACompoundTargetIsWrittenSoAWriteTheUnknownViewHidesIsRefused()
    {
        var box = UnknownViewDecisionTests.Generic("Box<>", null, "T");
        box.FieldsList.Add(new Field("Value", box.TypeParametersList[0], OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = box });
        f.Register(box);
        _ = f.Local("widened", f.Built.Interner.GetOrCreateConstructedType(box, [UnknownType.Instance]));
        var target = BindingFragments.Expression(
            BindingFragments.Identifier("widened"), new MemberAccessSuffixPostfixSuffixNode { Name = BindingFragments.Token("Value") });

        var compound = Assert.IsType<CompoundAssignmentExpression>(Bind(Assign(target, Number("2"), "+=")));

        Assert.True(Assert.IsType<MemberAccessExpression>(compound.Target).IsFailed);
        var refusal = Assert.Single(f.Diagnostics.ToImmutableArray(), diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        Assert.Equal("MIST0395", refusal.Number.Value);
        Assert.StartsWith("'Value' cannot be assigned on 'Box<unknown>'", refusal.Message, StringComparison.Ordinal);
    }

    // Int32's Standard division contracts and the ResultArithmetic helpers the long form calls when they
    // are not all proven, as exceptions Requirement 4 states them.
    private IMistType DivisionContracts()
    {
        f.Register(Integer);
        var refined = new HandBuiltRefinements();
        Contract("Nonzero", refined.Compare(Integer, ComparisonKind.Equal, 0L));
        Contract("QuotientDividend", refined.Compare(Integer, ComparisonKind.Equal, (long)int.MinValue));
        Contract("QuotientDivisor", refined.Compare(Integer, ComparisonKind.Equal, -1L));

        var result = new ResultModel().Result(Integer, f.Built.Type("DivisionError"));
        var helpers = f.Built.Type("ResultArithmetic");
        f.Register(helpers);
        var statics = DeclarationFragments.Public with { IsStatic = true };
        helpers.MethodsList.Add(new Method("DivideChecked", result, [new Parameter("a", Integer), new Parameter("b", Integer)], statics) { DeclaringType = helpers });
        helpers.MethodsList.Add(new Method("RemainderChecked", result, [new Parameter("a", Integer), new Parameter("b", Integer)], statics) { DeclaringType = helpers });
        helpers.MethodsList.Add(new Method("Remainder", Integer, [new Parameter("a", Integer), new Parameter("b", Integer)], statics) { DeclaringType = helpers });
        return result;
    }

    private void Contract(string name, Pattern excluded)
    {
        Integer.NestedTypes.Add(new TypeAlias(name, "Standard", Integer.Scope, Integer, new TypeAliasDeclarationNode())
        {
            AliasedType = new RefinedType(Integer, HandBuiltModel.Node(), name) { Predicate = new NegatedPattern(HandBuiltModel.Node(), Integer, excluded) },
        });
    }

    private Expression Bind(ExpressionNode expression)
    {
        return ExpressionBinder.BindExpression(expression, f.Binding, f.Builder);
    }

    private static ExpressionNode Number(string lexeme)
    {
        return BindingFragments.Expression(new IntegerLiteralExpressionPrimaryNode { IntegerLiteral = BindingFragments.Token(lexeme) });
    }

    private static AssignmentFormExpressionNode Assign(ExpressionNode target, ExpressionNode value, string operation)
    {
        var assignment = (AssignmentFormExpressionNode)target;
        assignment.Assignment.Group0 = new() { Operator = BindingFragments.Token(operation), Value = value };
        return assignment;
    }
}