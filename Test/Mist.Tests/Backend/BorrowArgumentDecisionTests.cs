using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;
using Mist.Tests.ProgramAnalysis;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class BorrowArgumentDecisionTests
{
    [Theory]
    [InlineData("Read", "readonly ref", true)]
    [InlineData("Read", "borrowed ref", true)]
    [InlineData("Read", "frozen", false)]
    [InlineData("Write", "readonly ref", false)]
    public void OnlyAnExplicitReferenceAtTheSameOverloadPositionRequiresAMarker(string name, string tier, bool expected)
    {
        var owner = HandBuiltModel.Class("Reader");
        var type = LendingConventionTests.Type("owned struct");
        var parameter = LendingConventionTests.Declared(type, "borrowed");
        var method = new Method("Read", type, [parameter], default) { DeclaringType = owner };
        var other = new Method(name, type, [LendingConventionTests.Declared(type, tier)], default) { DeclaringType = owner };
        owner.MethodsList.AddRange([method, other]);

        Assert.Equal(expected, BorrowMarker.Name(parameter, method) is not null);
    }

    [Theory]
    [InlineData("readonly owned struct", true)]
    [InlineData("owned struct", false)]
    [InlineData("owned class", true)]
    public void OnlyAWritableReceiverCanBePassedDirectly(string shape, bool temporary)
    {
        var receiver = new ThisExpression(HandBuiltModel.Node(), LendingConventionTests.Type(shape));

        Assert.Equal(temporary, BodyEmitter.SpillsAsTemporary(receiver));
    }

    [Theory]
    [InlineData("owned class", false, false, false)]
    [InlineData("owned class", false, true, true)]
    [InlineData("readonly owned struct", true, false, true)]
    [InlineData("readonly owned struct", false, true, true)]
    [InlineData("owned struct", false, true, true)]
    [InlineData("linear struct", false, true, false)]
    [InlineData("affine struct", false, true, false)]
    public void AnAliasNeedsWritableStorageThatLastsUntilTheCall(string shape, bool readOnly, bool acrossAwait, bool temporary)
    {
        var alias = new LocalVariable("alias", LendingConventionTests.Type(shape)) { IsRef = true, IsReadonly = readOnly };

        var timing = acrossAwait ? BodyEmitter.ArgumentTiming.AcrossAwait : BodyEmitter.ArgumentTiming.Immediate;
        Assert.Equal(temporary, BodyEmitter.SpillsAsTemporary(Ref(alias), timing));
    }

    [Theory]
    [InlineData("owned class", true)]
    [InlineData("readonly owned struct", true)]
    [InlineData("owned struct", false)]
    [InlineData("owned type parameter", false)]
    [InlineData("linear struct", false)]
    [InlineData("affine struct", false)]
    public void OnlyAStorageBorrowMustStillReachTheLocalAfterLaterEffects(string shape, bool temporary)
    {
        var value = Ref(new LocalVariable("value", LendingConventionTests.Type(shape)));

        Assert.Equal(temporary, BodyEmitter.SpillsAsTemporary(value, BodyEmitter.ArgumentTiming.BeforeEffects));
        Assert.Equal(temporary, BodyEmitter.SpillsAsTemporary(value, BodyEmitter.ArgumentTiming.AcrossAwait));
    }

    [Theory]
    [InlineData("local", false)]
    [InlineData("parameter", false)]
    [InlineData("field", false)]
    [InlineData("array element", false)]
    [InlineData("readonly local", true)]
    [InlineData("readonly field", true)]
    [InlineData("narrowed", true)]
    [InlineData("literal", true)]
    [InlineData("call", true)]
    [InlineData("property", true)]
    [InlineData("assignment", true)]
    [InlineData("coalesce", true)]
    [InlineData("sum", true)]
    public void AValueNeedsATemporaryUnlessItsStorageIsWritable(string shape, bool temporary)
    {
        var node = HandBuiltModel.Node();
        var integer = new HandBuiltModel().Type("Int32");
        var value = new LocalVariable("i", integer);
        var optional = new LocalVariable("maybe", SizedSequenceTypes.OptionalOf(integer));
        var get = new Method("Get", integer, [], default);
        var literal = HandBuiltModel.Literal(integer, 7L);
        Expression argument = shape switch
        {
            "local" => Ref(value),
            "parameter" => Ref(new Parameter("p", integer)),
            "field" or "readonly field" => Ref(new Field("Limit", integer, default,
                new MemberModifiers { IsStatic = true, IsReadonly = shape == "readonly field" })),
            "array element" => new IndexExpression(node, Ref(new LocalVariable("a", SizedSequenceTypes.ArrayOf(integer, null))), literal, integer),
            "readonly local" => Ref(new LocalVariable("limit", integer) { IsReadonly = true }),
            "narrowed" => new LocalReferenceExpression(node, optional, integer),
            "literal" => literal,
            "call" => new InvocationExpression(node, new MethodReferenceExpression(node, get), [], integer, get, []),
            "property" => new PropertyReferenceExpression(node, new Property("Value", integer, default)),
            "assignment" => Assign(value, literal),
            "coalesce" => new CoalesceExpression(node, Ref(optional), literal, integer),
            "sum" => new BinaryExpression(node, Ref(value), BinaryOperatorKind.Add, literal, integer),
            _ => throw new ArgumentOutOfRangeException(nameof(shape)),
        };

        Assert.Equal(temporary, BodyEmitter.SpillsAsTemporary(argument));
    }
}