using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class SwitchArgumentInferenceTests
{
    [Fact]
    public void SwitchArgumentsInferBareAndConstructedParametersFromTheirArms()
    {
        var fragments = new BindingFragments();
        var owner = HandBuiltModel.Class("Api");
        var list = HandBuiltModel.Class("List");
        list.TypeParametersList.Add(new TypeParameter("Element", 0, list.Scope, list));
        var integer = fragments.Built.Type("Int32");
        var text = fragments.Built.Type("String");
        var method = BindingFragments.Member(owner, "Pick", integer);
        var first = BindingFragments.Parameter(method, "T");
        var second = BindingFragments.Parameter(method, "V");
        var interner = fragments.Built.Interner;
        var listOfText = interner.GetOrCreateConstructedType(list, [text]);
        method.ParametersList.Add(new Parameter("first", first));
        method.ParametersList.Add(new Parameter("second", interner.GetOrCreateConstructedType(list, [second])));
        _ = fragments.Local("api", owner);
        _ = fragments.Local("n", integer);
        _ = fragments.Local("items", listOfText);

        var call = BindCall(fragments, "api.Pick(n switch { _ => n }, n switch { _ => items })");

        Assert.Same(method, call.Method);
        Assert.Equal([integer, text], Assert.IsType<MemberAccessExpression>(call.Receiver).TypeArguments);
        Assert.Same(integer, Assert.IsType<SwitchExpression>(call.Arguments[0]).Type);
        Assert.Same(listOfText, Assert.IsType<SwitchExpression>(call.Arguments[1]).Type);
        Assert.Empty(fragments.Diagnostics.Admitted);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AClosedSlotStillTargetsTheSwitchArms(bool stated)
    {
        var fragments = new BindingFragments();
        var owner = HandBuiltModel.Class("Api");
        var integer = fragments.Built.Type("Int32");
        var wide = fragments.Built.Type("Int64");
        var method = BindingFragments.Member(owner, "Pick", integer);
        var parameter = BindingFragments.Parameter(method, "T");
        method.ParametersList.Add(new Parameter("target", stated ? parameter : wide));
        method.ParametersList.Add(new Parameter("value", stated ? wide : parameter));
        _ = fragments.Local("api", owner);
        _ = fragments.Local("n", integer);
        var typeArguments = stated ? "<Int64>" : "";

        var call = BindCall(fragments, $"api.Pick{typeArguments}(n switch {{ _ => default }}, n)");

        var selection = Assert.IsType<SwitchExpression>(call.Arguments[0]);
        Assert.Same(wide, selection.Type);
        Assert.Same(wide, Assert.IsType<DefaultExpression>(Assert.Single(selection.Arms).Result).Type);
        Assert.Empty(fragments.Diagnostics.Admitted);
    }

    private static InvocationExpression BindCall(BindingFragments fragments, string text)
    {
        return Assert.IsType<InvocationExpression>(PostfixBinder.BindPostfix(ParsedSyntax.Postfix(text), fragments.Binding, fragments.Builder));
    }
}