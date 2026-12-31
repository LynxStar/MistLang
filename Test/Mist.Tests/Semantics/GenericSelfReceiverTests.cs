using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class GenericSelfReceiverTests
{
    [Fact]
    public void ACallPassingThisSelectsWhatATypedParameterSelects()
    {
        var tag = BindTag();
        var typed = SameCallIn(Method(tag, "Typed"));

        var call = SameCallIn(Method(tag, "Me"));

        Assert.Same(typed.Method, call.Method);
        Assert.Same(Assert.Single(typed.ParameterTypes!), Assert.Single(call.ParameterTypes!));
        Assert.Same(Assert.Single(typed.ParameterTypes!), Assert.IsType<ThisExpression>(Assert.Single(call.Arguments)).Type);
    }

    [Fact]
    public void AnOperatorOverThisSelectsWhatATypedOperandSelects()
    {
        var tag = BindTag();
        var mixed = Assert.IsType<BinaryExpression>(Returned(Method(tag, "Mixed")));

        var twice = Assert.IsType<BinaryExpression>(Returned(Method(tag, "Twice")));

        Assert.NotNull(mixed.Operator);
        Assert.Same(mixed.Operator, twice.Operator);
        Assert.Equal(mixed.ParameterTypes, twice.ParameterTypes, ReferenceEqualityComparer.Instance);
        Assert.Same(mixed.ParameterTypes![0], Assert.IsType<ThisExpression>(twice.Left).Type);
    }

    [Fact]
    public void AConstructorAndAnAccessorTypeThisAsAMethodDoes()
    {
        var tag = BindTag();
        var inMethod = ThisIn(Method(tag, "Me").Body!);

        Assert.Same(inMethod.Type, ThisIn(Assert.Single(tag.ConstructorsList).Body!).Type);
        Assert.Same(inMethod.Type, ThisIn(tag.PropertiesList.Single(property => property.Name == "Self").Getter!.Body!).Type);
    }

    private static ClassType BindTag()
    {
        var fragments = new BindingFragments();
        var tag = fragments.BuildClass("Tag<>", """
            public class Tag<T>
            {
                public T Held;
                public Tag<T> FromConstructor;

                public Tag(T held) { Held = held; FromConstructor = Same(this); }

                public static Tag<T> Same(Tag<T> other) { return other; }

                public static T operator +(Tag<T> left, Tag<T> right) { return right.Held; }

                public Tag<T> Me() { return Same(this); }

                public Tag<T> Typed(Tag<T> typed) { return Same(typed); }

                public T Twice() { return this + this; }

                public T Mixed(Tag<T> other) { return other + other; }

                public Tag<T> Self { get { return Same(this); } }
            }

            """);
        MemberBinder.BindAll([tag], fragments.Builder);
        Assert.Empty(fragments.Errors());
        return tag;
    }

    private static Method Method(MemberType owner, string name)
    {
        return owner.MethodsList.Single(method => method.Name == name);
    }

    private static Expression Returned(Method method)
    {
        var returned = Assert.IsType<ReturnStatement>(method.Body!.Statements.Last());
        Assert.NotNull(returned.Value);
        return returned.Value;
    }

    private static InvocationExpression SameCallIn(Method method)
    {
        return BodyWalker.DescendantsAndSelf(method.Body!).OfType<InvocationExpression>().Single(call => call.Method?.Name == "Same");
    }

    private static ThisExpression ThisIn(object body)
    {
        return BodyWalker.DescendantsAndSelf(body).OfType<ThisExpression>().First();
    }
}