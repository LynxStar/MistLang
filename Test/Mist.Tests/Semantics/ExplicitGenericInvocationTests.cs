using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.CallFragments;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class ExplicitGenericInvocationTests
{
    [Fact]
    public void StatedTypeArgumentsOnABareNameSelectTheMethod()
    {
        var f = new CallFragments();
        var owner = f.Class("Probe");
        var identity = Generic(owner, "Identity", true, ["T"], p => p[0], p => [p[0]]);
        var describe = Describe(f, owner);
        var apply = Apply(owner);

        Assert.Same(identity, Bind(f, owner, "Identity<int>(5)").Method);
        Assert.Same(describe, Bind(f, owner, "Describe<[int, string, bool]>(1, \"x\", true)").Method);
        Assert.Same(apply, Bind(f, owner, "Apply<int, string>(1, v => \"x\")").Method);
        Assert.Empty(f.Errors());
    }

    [Fact]
    public void StatedTypeArgumentsCloseTheTargetALambdaArgumentBindsAgainst()
    {
        var f = new CallFragments();
        var owner = f.Class("Probe");
        _ = Apply(owner);
        var applied = Bind(f, owner, "Apply<int, string>(1, v => \"x\")");
        var lambda = Assert.IsType<LambdaExpression>(applied.Arguments[1]);

        Assert.Equal("int", TypeDisplay.Mist(Assert.Single(lambda.Parameters).Type));
        Assert.Equal("func<int, string>", TypeDisplay.Mist(lambda.Type));
    }

    [Fact]
    public void ABracketedPackFillsTheOnePackSlot()
    {
        var f = new CallFragments();
        var owner = f.Class("Probe");
        _ = Describe(f, owner);
        var packed = Bind(f, owner, "Describe<[int, string, bool]>(1, \"x\", true)");
        var stated = Assert.IsType<MethodReferenceExpression>(packed.Receiver).TypeArguments;

        var pack = Assert.IsType<TypePackValue>(Assert.IsType<LiftedType>(Assert.Single(stated)).Value);
        var expected = new[] { f.Int, f.String, f.Type("Boolean") };
        Assert.Equal(expected, pack.Elements);
        Assert.Equal(expected, Assert.IsType<CallForm>(packed.Form).Arguments.Select(argument => argument.Target));
    }

    private static InvocationExpression Bind(CallFragments f, ClassType owner, string text)
    {
        var binding = new BindingContext(new BodyScope(new TypeScope(f.Fragment.Types, owner)), null);
        return Assert.IsType<InvocationExpression>(PostfixBinder.BindPostfix(ParsedSyntax.Postfix(text), binding, f.Fragment.Builder));
    }

    private static Method Apply(ClassType owner)
    {
        return Generic(owner, "Apply", true, ["TIn", "TOut"], p => p[1], p => [p[0], new FunctionType([p[0]], p[1])]);
    }

    private static Method Describe(CallFragments f, ClassType owner)
    {
        var method = Generic(owner, "Describe", true, ["TArgs"], _ => f.Int,
            p => [f.Built.Interner.GetOrCreateTupleType([new SpreadType(p[0])])]);
        var pack = Assert.Single(method.TypeParametersList);
        pack.IsDependent = true;
        pack.PackKind = TypePackKind.Unbracketed;
        pack.Domain = (MistType)f.Array(f.Type("Type"));
        Assert.Single(method.ParametersList).IsFlattened = true;
        return method;
    }
}