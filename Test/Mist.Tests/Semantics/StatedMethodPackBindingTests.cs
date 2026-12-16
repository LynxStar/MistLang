using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class StatedMethodPackBindingTests
{
    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 2)]
    [InlineData(false, 0)]
    public void AnExplicitPackUnusedInValueParametersReachesTheSelectedCall(bool isStatic, int width)
    {
        var f = new BindingFragments();
        var owner = HandBuiltModel.Class("Meter");
        var text = f.Built.Type("String");
        var integer = f.Built.Type("Int32");
        var array = f.Built.Type("Array<,>");
        f.Register(array);
        var method = new Method(isStatic ? "Broad" : "Wide", integer, [new Parameter("x", text)],
            DeclarationFragments.Public with { IsStatic = isStatic })
        {
            Scope = owner.Scope,
            DeclaringType = owner,
        };
        var pack = BindingFragments.Parameter(method, "Ts");
        pack.IsDependent = true;
        pack.PackKind = TypePackKind.Unbracketed;
        pack.Domain = new ConstructedType(array, [f.Built.Type("Type"), f.Built.Interner.GetOrCreateUnknownValue(integer)]);
        var node = HandBuiltModel.Node();
        var receiver = isStatic ? new TypeReferenceExpression(node, owner) : f.Local("meter", owner);
        var group = new MethodGroupExpression(node, receiver, method.Name, [method], null);
        var stated = width switch
        {
            0 => new TypeArgumentListNode { TypeArgument = new BracketedPackTypeArgumentTypeArgumentNode() },
            1 => BindingFragments.TypeArguments("Int32"),
            _ => BindingFragments.TypeArguments("Int32", "String"),
        };
        var target = Assert.IsType<MethodGroupExpression>(
            StatedMethodArguments.Bind(group, stated, method.Name, node, f.Binding, f.Builder));
        var value = BindingFragments.Expression(new StringLiteralExpressionPrimaryNode { StringLiteral = BindingFragments.Token("\"t\"") });

        var call = Assert.IsType<InvocationExpression>(PostfixBinder.BindInvocation(node, target,
            BindingFragments.Arguments(value), target.StatedTypeArguments, f.Binding, f.Builder));

        Assert.Same(method, call.Method);
        var (_, arguments) = Assert.Single(f.Built.Model.GenericCalls.All());
        var lifted = Assert.IsType<LiftedType>(Assert.Single(arguments));
        Assert.Equal(new[] { integer, text }.Take(width), Assert.IsType<TypePackValue>(lifted.Value).Elements);
        Assert.Equal(width, Assert.Single(Assert.Single(f.Built.Model.VariadicUses.WidthsOf(method))));
        Assert.Empty(f.Diagnostics.Admitted);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(true, false)]
    public void AFixedTypeArityWinsAnExplicitPackTieInEitherDeclarationOrder(bool packFirst, bool fixedApplicable)
    {
        var (f, group, expected) = BindExplicitPackOverloads(packFirst, fixedApplicable);
        var value = BindingFragments.Expression(new StringLiteralExpressionPrimaryNode { StringLiteral = BindingFragments.Token("\"t\"") });

        var call = Assert.IsType<InvocationExpression>(PostfixBinder.BindInvocation(group.Node, group,
            BindingFragments.Arguments(value), group.StatedTypeArguments, f.Binding, f.Builder));

        Assert.Same(expected, call.Method);
        Assert.Empty(f.Diagnostics.Admitted);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(true, false)]
    public void AnExplicitMethodGroupPrefersTheApplicableFixedTypeArity(bool packFirst, bool fixedApplicable)
    {
        var (f, group, expected) = BindExplicitPackOverloads(packFirst, fixedApplicable);
        var target = new FunctionType([f.Built.Type("String")], f.Built.Type("Int32"));

        var reference = Assert.IsType<FunctionReferenceExpression>(
            MethodGroupConversion.Convert(group, target, f.Builder, out var ambiguous));

        Assert.False(ambiguous);
        Assert.Same(expected, reference.Method);
        Assert.Empty(f.Diagnostics.Admitted);
    }

    private static (BindingFragments Fragments, MethodGroupExpression Group, Method Expected) BindExplicitPackOverloads(
        bool packFirst, bool fixedApplicable)
    {
        var f = new BindingFragments();
        var owner = HandBuiltModel.Class("Meter");
        var integer = f.Built.Type("Int32");
        var text = f.Built.Type("String");
        var array = f.Built.Type("Array<,>");
        f.Register(array);
        var fixedArity = BindingFragments.Member(owner, "Pick", integer, fixedApplicable ? text : integer);
        _ = BindingFragments.Parameter(fixedArity, "T");
        _ = BindingFragments.Parameter(fixedArity, "U");
        var variadic = BindingFragments.Member(owner, "Pick", integer, text);
        var pack = BindingFragments.Parameter(variadic, "Ts");
        pack.IsDependent = true;
        pack.PackKind = TypePackKind.Unbracketed;
        pack.Domain = new ConstructedType(array, [f.Built.Type("Type"), f.Built.Interner.GetOrCreateUnknownValue(integer)]);
        var node = HandBuiltModel.Node();
        var group = new MethodGroupExpression(node, f.Local("meter", owner), "Pick",
            packFirst ? [variadic, fixedArity] : [fixedArity, variadic], null);
        var bound = Assert.IsType<MethodGroupExpression>(
            StatedMethodArguments.Bind(group, BindingFragments.TypeArguments("Int32", "String"), group.MemberName, node, f.Binding, f.Builder));

        return (f, bound, fixedApplicable ? fixedArity : variadic);
    }
}