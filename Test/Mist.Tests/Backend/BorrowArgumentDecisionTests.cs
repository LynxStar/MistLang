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
    [InlineData("readonly owned struct", true)]
    [InlineData("owned struct", false)]
    [InlineData("owned class", true)]
    public void OnlyAWritableReceiverCanBePassedDirectly(string shape, bool temporary)
    {
        var receiver = new ThisExpression(HandBuiltModel.Node(), LendingConventionTests.Type(shape));

        Assert.Equal(temporary, BodyEmitter.SpillsAsTemporary(receiver));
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