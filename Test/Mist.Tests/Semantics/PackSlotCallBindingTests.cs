using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class PackSlotCallFragmentTests
{
    [Theory]
    [InlineData("int, int, int", "int a, int b")]
    [InlineData("int", "")]
    public void AQualifiedMemberNamesTheClosingItsBaseListBindsThePackIn(string arguments, string parameters)
    {
        var types = $"public class Named : IApplier<{arguments}> {{ int IApplier<{arguments}>.Apply({parameters}) {{ return 1; }} }}";

        var f = new PackFragments();
        var contract = new AbstractType("IApplier<,>", "Probe", f.Binding.Types, null, null);
        var args = f.Pack("TArgs", contract.Scope, owner: contract);
        contract.TypeParametersList.Add(args);
        var result = CallFragments.Parameter(contract, "TResult");
        var slot = CallFragments.Method(contract, "Apply", result, false, f.OpenTuple(args));
        slot.ParametersList[0].IsFlattened = true;
        f.Binding.Register(contract);

        var type = f.Binding.BuildClass("Named", types);

        Assert.Same(Assert.Single(type.BaseAbstractTypes), Assert.Single(type.MethodsList).ImplementedClosing);
    }

    [Theory]
    [InlineData("new Adder().Apply(2, 3)", "Adder", 2)]
    [InlineData("new Constant().Apply()", "Constant", 0)]
    [InlineData("new Both().Apply(2, 3)", "Both", 2)]
    [InlineData("new Both().Apply((2, 3))", "Both", 1)]
    [InlineData("new Pre<string, bool>().Apply(1, \"x\", true)", "Pre<>", 2)]
    [InlineData("applier.Apply(2, 3)", "IApplier<,>", 1)]
    [InlineData("constant.Apply()", "IApplier<,>", 1)]
    public void ACallBindsTheDeclarationTheReceiverAnswersWith(string expression, string declaring, int parameters)
    {
        var f = Fixture();
        var call = Assert.IsType<InvocationExpression>(f.BindPostfix(expression));

        Assert.Equal(declaring, call.Method?.DeclaringType?.Name);
        Assert.Equal(parameters, call.Method?.ParametersList.Count);
    }

    [Theory]
    [InlineData("applier.Apply(2)")]
    [InlineData("applier.Apply(1, 2, 3)")]
    [InlineData("applier.Apply((2, 3))")]
    [InlineData("constant.Apply(1)")]
    public void ACallThroughTheAbstract_TakesExactlyTheWidthThePackWasBoundTo(string expression)
    {
        var f = Fixture();
        _ = f.BindPostfix(expression);

        _ = Assert.Single(f.Errors("MIST0385"));
    }

    private static BindingFragments Fixture()
    {
        var f = new PackFragments();
        var contract = new AbstractType("IApplier<,>", "Probe", f.Binding.Types, null, null);
        var args = f.Pack("TArgs", contract.Scope, owner: contract);
        contract.TypeParametersList.Add(args);
        var result = CallFragments.Parameter(contract, "TResult");
        var slot = CallFragments.Method(contract, "Apply", result, false, f.OpenTuple(args));
        slot.ParametersList[0].IsFlattened = true;
        f.Binding.Register(contract);

        ConstructedType closing(params IMistType[] items)
        {
            return new ConstructedType(contract, [f.PackValue(args, items), f.Int]);
        }

        var two = closing(f.Int, f.Int);
        var empty = closing();
        var adder = f.Class("Adder");
        adder.BaseAbstractTypes.Add(two);
        _ = CallFragments.Method(adder, "Apply", f.Int, false, f.Int, f.Int);
        var constant = f.Class("Constant");
        constant.BaseAbstractTypes.Add(empty);
        _ = CallFragments.Method(constant, "Apply", f.Int, false);
        var both = f.Class("Both");
        both.BaseAbstractTypes.Add(two);
        _ = CallFragments.Method(both, "Apply", f.Int, false, f.Int, f.Int);
        _ = CallFragments.Method(both, "Apply", f.Int, false, new TupleType([f.Int, f.Int]));

        var pre = f.Class("Pre<>");
        var rest = f.Pack("TRest", pre.Scope, owner: pre);
        pre.TypeParametersList.Add(rest);
        pre.BaseAbstractTypes.Add(closing(f.Int, new SpreadType(rest)));
        var apply = CallFragments.Method(pre, "Apply", f.Int, false, f.Int, f.OpenTuple(rest));
        apply.ParametersList[1].IsFlattened = true;
        _ = f.Binding.Local("applier", two);
        _ = f.Binding.Local("constant", empty);
        return f.Binding;
    }
}