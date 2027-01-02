using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class VariadicMethodGroupBindingTests
{
    [Fact]
    public void SettleRecordsTheWidthFixedByTheTarget()
    {
        var f = new BindingFragments();
        var method = VariadicMethodGroupClosingTests.Describe(f.Built);
        var group = VariadicMethodGroupClosingTests.Group(method);
        var target = new FunctionType([f.Built.Type("Int32"), f.Built.Type("String")], f.Built.Type("Int32"));

        Assert.True(MethodGroupConversion.Accepts(group, target, f.Built.Interner));
        Assert.Same(f.Built.Type("Int32"), MethodGroupConversion.ResultType(group, target.ParameterTypes, f.Built.Interner));
        _ = Assert.IsType<FunctionReferenceExpression>(MethodGroupConversion.Convert(group, target, f.Built.Interner));
        Assert.Empty(f.Built.Model.VariadicUses.All());
        Assert.Empty(f.Built.Model.GenericCalls.All());
        Assert.Empty(f.Built.Model.ConstructorConstraintClosures.Closings);

        var settled = MethodGroupConversion.SettleArgument(group, target, f.Builder, null);

        Assert.Same(method, Assert.IsType<FunctionReferenceExpression>(settled).Method);
        var call = Assert.Single(f.Built.Model.GenericCalls.All());
        Assert.Same(method, call.Method);
        _ = Assert.Single(call.TypeArguments);
        Assert.Same(group.Node, Assert.Single(f.Built.Model.ConstructorConstraintClosures.Closings).Node);
        Assert.Equal(new[] { 2 }, Assert.Single(f.Built.Model.VariadicUses.WidthsOf(method)));
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void EachDeferredGroupGetsTheInferredCallsElementSignature()
    {
        var f = new BindingFragments();
        var integer = f.Built.Type("Int32");
        var one = f.Function("One", integer);
        var show = f.Function("Show", f.Built.Type("Void"));
        var tag = BindingFragments.Parameter(show, "T");
        var callback = new FunctionType([], integer);
        var array = f.Built.Interner.GetOrCreateConstructedType(
            f.Built.Type("Array<,>"), [callback, f.Built.Interner.GetOrCreateUnknownValue(integer)]);
        show.ParametersList.AddRange([new Parameter("tag", tag), new Parameter("items", array) { IsFlattened = true }]);
        Expression[] arguments = [HandBuiltModel.Literal(integer, 1), VariadicMethodGroupClosingTests.Group(one), VariadicMethodGroupClosingTests.Group(one)];

        var choice = OverloadResolution.Select([show], arguments, null, null, f.Built.Interner);
        var settled = MethodGroupConversion.Settle(arguments, choice.Form, f.Builder);

        Assert.Same(show, choice.Selected);
        Assert.Equal(3, settled.Count);
        Assert.All(settled.Skip(1), value => Assert.Same(one, Assert.IsType<FunctionReferenceExpression>(value).Method));
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void InferredCallLearnsItsResultFromTheVariadicGroupAndSettlesIt()
    {
        var f = new BindingFragments();
        var apply = f.Function("Apply", f.Built.Type("Int32"));
        var t = BindingFragments.Parameter(apply, "T");
        var r = BindingFragments.Parameter(apply, "R");
        apply.ParametersList.AddRange([new Parameter("value", t), new Parameter("f", new FunctionType([t], r))]);
        var describe = VariadicMethodGroupClosingTests.Describe(f.Built);
        var arguments = new Expression[] { HandBuiltModel.Literal(f.Built.Type("Int32"), 4), VariadicMethodGroupClosingTests.Group(describe) };

        var choice = OverloadResolution.Select([apply], arguments, null, null, f.Built.Interner);

        Assert.Same(apply, choice.Selected);
        Assert.Same(f.Built.Type("Int32"), choice.Substitution.Apply(r, f.Built.Interner));
        var settled = MethodGroupConversion.Settle(arguments, choice.Form, f.Builder);
        Assert.Same(describe, Assert.IsType<FunctionReferenceExpression>(settled[1]).Method);
        Assert.Equal(new[] { 1 }, Assert.Single(f.Built.Model.VariadicUses.WidthsOf(describe)));
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }
}