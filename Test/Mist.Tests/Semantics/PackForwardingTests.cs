using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class PackForwardingTests
{
    [Theory]
    [InlineData("open", "Sinks.Count(args...)")]
    [InlineData("open", "Sinks.Count<[TArgs...]>(args...)")]
    [InlineData("open", "Sinks.Tagged(\"t\", args...)")]
    [InlineData("same receiver pack", "b.Apply(args...)")]
    [InlineData("named", "Sinks.Named(args...)")]
    [InlineData("default", "Sinks.Zeroed(args...)")]
    public void ASpreadIntoAParameterOverTheSamePack_StaysASpreadOfThatPack(string source, string call)
    {
        var (f, pack) = Forwarding(source);
        var invocation = Assert.IsType<InvocationExpression>(f.BindPostfix(call));

        Assert.Empty(f.Errors());
        _ = Assert.IsType<SpreadExpression>(invocation.Arguments[^1]);

        var slot = Assert.IsType<TupleType>(invocation.ParameterTypes![^1]);
        var element = Assert.IsType<SpreadType>(Assert.Single(slot.ElementTypes));
        Assert.Same(pack, element.Operand);
    }

    [Fact]
    public void ASpreadIntoAConstructorOverTheSamePack_StaysASpread()
    {
        var (f, _) = Forwarding("open");
        var creation = Assert.IsType<NewExpression>(f.BindPostfix("new Boxed<TArgs...>(args...)"));

        Assert.Empty(f.Errors());
        _ = Assert.IsType<SpreadExpression>(Assert.Single(creation.Arguments));
    }

    [Theory]
    [InlineData("open", "Sinks.Sum3(args...)")]
    [InlineData("open", "Sinks.One(args...)")]
    [InlineData("open", "Sinks.Lead(args...)")]
    [InlineData("open", "Sinks.All(args...)")]
    [InlineData("open", "Sinks.Count(1, args...)")]
    [InlineData("closed receiver pack", "b.Apply(args...)")]
    [InlineData("other receiver pack", "b.Apply(args...)")]
    [InlineData("open", "Sinks.Named(args...)")]
    [InlineData("open", "Sinks.Named<[TArgs...]>(args...)")]
    [InlineData("open", "Sinks.Zeroed(args...)")]
    [InlineData("default", "Sinks.Named(args...)")]
    public void ASpreadIntoAnythingElse_IsRefused(string source, string call)
    {
        var (f, _) = Forwarding(source);
        _ = f.BindPostfix(call);

        _ = Assert.Single(f.Errors("MIST0415"));
    }

    private static (BindingFragments Binding, TypeParameter Pack) Forwarding(string source)
    {
        var f = new PackFragments();
        var binding = f.Binding;
        var named = new AbstractType("INamed", "Probe", binding.Types, null, null);
        _ = CallFragments.Method(named, "Name", f.Text, isStatic: false);
        var pack = f.Pack("TArgs", binding.Types);
        binding.Register(pack);
        _ = binding.Local("args", f.OpenTuple(pack));
        var namedConstraint = new TypeConstraint(named);
        var defaultConstraint = new KeywordConstraint(TypeParameterConstraintKind.Default);
        if(source == "named")
        {
            pack.ConstraintsList.Add(namedConstraint);
        }
        else if(source == "default")
        {
            pack.ConstraintsList.Add(defaultConstraint);
        }

        var sinks = f.Class("Sinks");
        _ = CallFragments.Method(sinks, "Sum3", f.Int, true, f.Int, f.Int, f.Int);
        _ = CallFragments.Method(sinks, "One", f.Int, true, f.Int);
        var all = CallFragments.Method(sinks, "All", f.Int, true, f.Types.Resolver.ConstructArray(f.Int, length: null));
        all.ParametersList[0].IsFlattened = true;
        Sink(f, sinks, "Count");
        Sink(f, sinks, "Tagged", first: f.Text);
        Sink(f, sinks, "Lead", first: f.Int);
        Sink(f, sinks, "Named", namedConstraint);
        Sink(f, sinks, "Zeroed", defaultConstraint);

        var box = f.Class("Boxed<>");
        var slot = f.Pack("TArgs", box.Scope, owner: box);
        box.TypeParametersList.Add(slot);
        var tuple = f.OpenTuple(slot);
        var apply = CallFragments.Method(box, "Apply", f.Int, false, tuple);
        apply.ParametersList[0].IsFlattened = true;
        var constructor = CallFragments.Constructor(box, tuple);
        constructor.ParametersList[0].IsFlattened = true;
        if(source.EndsWith("receiver pack", StringComparison.Ordinal))
        {
            var other = f.Pack("TOther", binding.Types);
            IMistType[] elements = source switch
            {
                "same receiver pack" => [new SpreadType(pack)],
                "other receiver pack" => [new SpreadType(other)],
                _ => [f.Int, f.Text],
            };
            _ = binding.Local("b", new ConstructedType(box, [f.PackValue(slot, elements)]));
        }

        return (binding, pack);
    }

    private static void Sink(PackFragments f, ClassType owner, string name, TypeParameterConstraint? constraint = null, IMistType? first = null)
    {
        var method = CallFragments.Method(owner, name, f.Int, isStatic: true);
        var pack = f.Pack("TArgs", method.Scope!);
        method.TypeParametersList.Add(pack);
        if(constraint is not null)
        {
            pack.ConstraintsList.Add(constraint);
        }

        if(first is not null)
        {
            method.ParametersList.Add(new Parameter("first", first));
        }

        method.ParametersList.Add(new Parameter("args", f.OpenTuple(pack)) { IsFlattened = true });
    }
}