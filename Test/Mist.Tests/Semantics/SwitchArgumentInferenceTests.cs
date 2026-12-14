using Mist.Generated;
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

        var call = BindCall(fragments, Call(Switch(BindingFragments.Identifier("n")), Switch(BindingFragments.Identifier("items"))));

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
        var syntax = Call(
            Switch(BindingFragments.At<DefaultLiteralExpressionPrimaryNode>()),
            BindingFragments.Expression(BindingFragments.Identifier("n")));
        syntax.TypeArgs = stated ? BindingFragments.TypeArguments("Int64") : null;

        var call = BindCall(fragments, syntax);

        var selection = Assert.IsType<SwitchExpression>(call.Arguments[0]);
        Assert.Same(wide, selection.Type);
        Assert.Same(wide, Assert.IsType<DefaultExpression>(Assert.Single(selection.Arms).Result).Type);
        Assert.Empty(fragments.Diagnostics.Admitted);
    }

    private static InvocationExpression BindCall(BindingFragments fragments, MethodCallSuffixPostfixSuffixNode call)
    {
        return Assert.IsType<InvocationExpression>(fragments.Bind(BindingFragments.Identifier("api"), call));
    }

    private static MethodCallSuffixPostfixSuffixNode Call(params ExpressionNode[] arguments)
    {
        var call = BindingFragments.At<MethodCallSuffixPostfixSuffixNode>();
        call.Name = BindingFragments.Token("Pick");
        call.Arguments = BindingFragments.Arguments(arguments);
        return call;
    }

    private static ExpressionNode Switch(PrimaryNode result)
    {
        var selection = BindingFragments.At<SwitchExpressionSuffixPostfixSuffixNode>();
        selection.Arms = new SwitchArmListNode
        {
            SwitchArm = new SwitchArmNode
            {
                Pattern = new PatternNode
                {
                    OrPattern = new OrPatternNode
                    {
                        Left = new AndPatternNode
                        {
                            Left = new DirectPatternUnaryPatternNode { Primary = new DiscardPatternPrimaryPatternNode() },
                        },
                    },
                },
                Result = BindingFragments.Expression(result),
            },
        };
        return BindingFragments.Expression(BindingFragments.Identifier("n"), selection);
    }
}