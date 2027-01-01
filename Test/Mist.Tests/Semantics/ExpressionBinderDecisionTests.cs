using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class ExpressionBinderDecisionTests
{
    private readonly BindingFragments f = new();

    [Fact]
    public void AConstructedAbstractIsRefusedLikeABareOne()
    {
        var shape = new AbstractType("Shape<>", "Probe", f.Types, null, null);
        shape.TypeParametersList.Add(new TypeParameter("T", 0, shape.Scope, shape));
        f.Register(shape);
        var creation = ParsedSyntax.Primary("new Shape<Int32>()");

        _ = Assert.IsType<ErrorExpression>(ExpressionBinder.BindPrimary(creation, f.Binding, f.Builder));

        Assert.Same(ProgramModelDiagnostics.AbstractConstructed, Assert.Single(f.Diagnostics.Admitted).Descriptor);
    }

    [Theory]
    [InlineData("new Counter<Natural>()", true)]
    [InlineData("new()", true)]
    [InlineData("default(Counter<Natural>)", true)]
    [InlineData("default", true)]
    [InlineData("new Counter<15>()", false)]
    [InlineData("new()", false)]
    [InlineData("default(Counter<15>)", false)]
    [InlineData("default", false)]
    public void OnlyAClosingThatNamesOneValueIsCreatedOrDefaulted(string form, bool refined)
    {
        var int32 = f.Built.Type("Int32");
        var counter = HandBuiltSlots.Generic(HandBuiltModel.Class("Counter<>"), "N", int32);
        f.Register(counter);
        var natural = HandBuiltRefinements.RefinePattern(int32, new ComparisonPattern(
            HandBuiltModel.Node(), int32, ComparisonKind.GreaterThanOrEqual, HandBuiltModel.Literal(int32, 0L)), "Natural");
        f.Register(natural);
        IMistType argument = refined
            ? f.Built.Interner.GetOrCreateRefinement(int32, natural, contract: null, counter.TypeParametersList[0])
            : f.Built.Interner.LiftLiteral(int32, 15L);
        var closing = f.Built.Interner.GetOrCreateConstructedType(counter, [argument]);
        var syntax = ParsedSyntax.Primary(form);

        Expression bound;
        using(f.Binding.PushTargetType(closing))
        {
            bound = ExpressionBinder.BindPrimary(syntax, f.Binding, f.Builder);
        }

        if(refined)
        {
            Assert.Empty(Assert.IsType<ErrorExpression>(bound).Children);
            var refusal = Assert.Single(f.Diagnostics.Admitted);
            Assert.Same(ProgramModelDiagnostics.ClosingHasNoValue, refusal.Descriptor);
            Assert.Equal(1, refusal.Position().Start.Column);
        }
        else
        {
            Assert.Empty(f.Diagnostics.Admitted);
            Assert.Same(closing, syntax is DefaultExpressionPrimaryNode or DefaultLiteralExpressionPrimaryNode
                ? Assert.IsType<DefaultExpression>(bound).Type
                : Assert.IsType<NewExpression>(bound).Type);
        }
    }

    [Theory]
    [InlineData("new Counter<unknown>()")]
    [InlineData("new()")]
    public void ACreationThatLeavesASlotUnknownNamesNoValueToCreateWith(string form)
    {
        var counter = HandBuiltSlots.Generic(HandBuiltModel.Class("Counter<>"), "N", f.Built.Type("Int32"));
        f.Register(counter);
        var closing = f.Built.Interner.GetOrCreateConstructedType(counter, [UnknownType.Instance]);
        var syntax = ParsedSyntax.Primary(form);

        Expression bound;
        using(f.Binding.PushTargetType(closing))
        {
            bound = ExpressionBinder.BindPrimary(syntax, f.Binding, f.Builder);
        }

        Assert.Empty(Assert.IsType<ErrorExpression>(bound).Children);
        var refusal = Assert.Single(f.Diagnostics.Admitted);
        Assert.Same(ProgramModelDiagnostics.ClosingHasNoValue, refusal.Descriptor);
        Assert.Equal(1, refusal.Position().Start.Column);
    }

    [Fact]
    public void AnArrayOfAFuncWithNoResultIsRefusedAndKeepsItsElementFailure()
    {
        var func = f.Built.Type("Func<,>");
        func.TypeParametersList.Add(new TypeParameter("TArgs", 0, func.Scope, func)
        {
            PackKind = TypePackKind.Unbracketed,
            Domain = HandBuiltModel.Class("TypeArray"),
        });
        func.TypeParametersList.Add(new TypeParameter("TResult", 1, func.Scope, func));
        f.Register(func);
        f.Register(f.Built.Type("Array<,>"));
        var creation = ParsedSyntax.Primary("new Func<>[1]");

        var array = Assert.IsType<ArrayCreationExpression>(ExpressionBinder.BindPrimary(creation, f.Binding, f.Builder));

        Assert.True(array.ElementTypeIsFailed);
        Assert.Same(ErrorType.Instance, array.ElementType);
        Assert.Same(ProgramModelDiagnostics.FunctionTypeNeedsAResult, Assert.Single(f.Diagnostics.Admitted).Descriptor);
    }
}