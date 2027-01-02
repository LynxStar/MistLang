using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

public sealed class ObjectCreationBindingTests
{
    [Theory]
    [Trait("Tier", "1")]
    [InlineData("Standard", "ValueTask<>", true, false)]
    [InlineData("Other", "ValueTask<>", true, true)]
    [InlineData("Standard", "ValueTask", true, true)]
    [InlineData("Probe", "Box", false, false)]
    public void OnlyTheExactIntrinsicValueTaskKeepsItsStructConstructor(string space, string name, bool intrinsic, bool lacks)
    {
        var definition = new ClassType(name, space, null, null, null) { Modifiers = new MemberModifiers { IsIntrinsic = intrinsic } };

        Assert.Equal(lacks, ObjectCreationBinding.LacksParameterless(definition, WellKnownTypes.ValueTaskGeneric.FullyQualifiedName));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false)]
    [InlineData(true)]
    public void OnlyAnAcceptedNewtypeSourceExposesItsInstanceConstructors(bool rejected)
    {
        var source = HandBuiltModel.Class("Source<>");
        var instance = new Constructor(source.Name, source, [], DeclarationFragments.Public);
        source.ConstructorsList.Add(new Constructor(source.Name, source, [], new MemberModifiers { IsStatic = true }));
        source.ConstructorsList.Add(instance);
        var closed = new ConstructedType(source, [HandBuiltModel.Struct("Item")]);
        var wrapper = HandBuiltModel.Newtype("Wrapper", closed);
        wrapper.SourceRejected = rejected;

        var candidates = ExpressionBinder.ConstructorsOf(wrapper);

        if(rejected)
        {
            Assert.Empty(candidates);
        }
        else
        {
            Assert.Same(instance, Assert.Single(candidates));
        }
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false)]
    [InlineData(true)]
    public void OnlyAPreviouslyFailedAbsentTargetRetainsTheAttempt(bool failed)
    {
        var f = new BindingFragments();
        var syntax = ParsedSyntax.Postfix("new()").Target;
        using var target = f.Binding.PushTargetType(null, failed);

        var error = Assert.IsType<ErrorExpression>(f.Bind(syntax));

        Assert.Same(syntax, error.Node);
        if(failed)
        {
            var attempt = Assert.IsType<NewExpression>(Assert.Single(error.Children));
            Assert.Same(syntax, attempt.Node);
            Assert.Same(ErrorType.Instance, attempt.Type);
            Assert.Empty(f.Diagnostics.ToImmutableArray());
        }
        else
        {
            Assert.Empty(error.Children);
            Assert.Equal("MIST0378", Assert.Single(f.Diagnostics.ToImmutableArray()).Number.Value);
        }
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(true)]
    [InlineData(false)]
    public void AnExplicitEmptyCandidateListDoesNotRediscoverDeclaredConstructors(bool supplied)
    {
        var f = new BindingFragments();
        var owner = HandBuiltModel.Class("Bag");
        var declared = new Constructor(owner.Name, owner, [], DeclarationFragments.Public) { DeclaringType = owner, Scope = owner.Scope };
        owner.ConstructorsList.Add(declared);
        var syntax = ParsedSyntax.Postfix("new Bag()").Target;

        var (_, choice) = ExpressionBinder.BindConstructorCall(owner, null, syntax, f.Binding, f.Builder, supplied ? [] : null);

        Assert.Same(supplied ? null : declared, choice.Selected);
        Assert.Null(choice.FailureExpression);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }
}