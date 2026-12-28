using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.DeclarationFragments;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class DistinctOverloadSignatureTests
{
    private readonly DeclarationFragments fragment = new();
    private IMistType Int => fragment.Built.Type("Int32");

    [Theory]
    [InlineData("parameter-count")]
    [InlineData("ref")]
    [InlineData("arity")]
    [InlineData("newtype")]
    [InlineData("optional")]
    [InlineData("failed")]
    [InlineData("failed-argument")]
    public void DistinctOrUnresolvedParametersDoNotRepeat(string shape)
    {
        var sink = fragment.Class("Sink");
        var first = Method(sink, "Take", Int, Int);
        var second = Method(sink, "Take", Int, Int);
        switch(shape)
        {
            case "parameter-count":
                second.ParametersList.Add(new Parameter("b", Int));
                break;
            case "ref":
                first.ParametersList[0] = ByRef();
                break;
            case "arity":
                _ = Parameter(first, sink.Scope, "T");
                break;
            case "newtype":
                first.ParametersList[0].Type = Newtype("Meters", Int);
                break;
            case "optional":
                first.ParametersList[0].Type = new UnionType([Int, fragment.Built.Type("Void")]);
                break;
            case "failed":
                first.ParametersList[0].Type = second.ParametersList[0].Type = ErrorType.Instance;
                break;
            case "failed-argument":
                first.ParametersList[0].Type = second.ParametersList[0].Type = new ConstructedType(Class("Box<>"), [ErrorType.Instance]);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(shape));
        }

        Assert.False(OverloadSignature.Repeats(second, first));
    }

    [Fact]
    public void GenericParameterPositionsAreDistinct()
    {
        var sink = fragment.Class("Sink");
        Method take(bool reverse)
        {
            var method = Method(sink, "Take", Int);
            var t = Parameter(method, sink.Scope, "T");
            var u = Parameter(method, sink.Scope, "U");
            method.ParametersList.AddRange([new Parameter("a", reverse ? u : t), new Parameter("b", reverse ? t : u)]);
            return method;
        }

        Assert.False(OverloadSignature.Repeats(take(true), take(false)));
    }

    [Fact]
    public void DifferentOwnerParametersAreDistinct()
    {
        var pair = fragment.Class("Pair<,>");
        var a = Parameter(pair, pair.Scope, "A");
        var b = Parameter(pair, pair.Scope, "B");

        Assert.False(OverloadSignature.Repeats(Method(pair, "Take", Int, b), Method(pair, "Take", Int, a)));
    }

    [Fact]
    public void MethodParameterShadowsTheOwnerParameter()
    {
        var owner = fragment.Class("Shadow<>");
        var outer = Parameter(owner, owner.Scope, "T");
        var first = Method(owner, "Take", Int);
        var inner = Parameter(first, owner.Scope, "T");
        first.ParametersList.Add(new Parameter("a", inner));
        var second = Method(owner, "Take", Int, outer);
        _ = Parameter(second, owner.Scope, "U");

        Assert.False(OverloadSignature.Repeats(second, first));
    }

    [Fact]
    public void AGenericThatCollidesOnlyAfterSubstitution_IsNotADuplicate()
    {
        var owner = fragment.Class("Keyed<>");
        var k = Parameter(owner, owner.Scope, "K");
        var first = Method(owner, "Take", Int, k);
        var second = Method(owner, "Take", Int, Int);
        var closing = TypeSubstitution.ForReceiver(new ConstructedType(owner, [Int]));

        Assert.True(OverloadSignature.Repeats(second, first, closing));
        Assert.False(OverloadSignature.Repeats(second, first));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SameSimpleNameInDifferentOwnersIsDistinct(bool boxed)
    {
        var sink = fragment.Class("Sink");
        var box = fragment.Class("Box<>");
        _ = Parameter(box, box.Scope, "T");
        Method take(string owner)
        {
            var widget = fragment.Class("Widget", fragment.Class(owner));
            return Method(sink, "Take", Int, boxed ? new ConstructedType(box, [widget]) : widget);
        }

        Assert.False(OverloadSignature.Repeats(take("Right"), take("Left")));
    }

    [Fact]
    public void IndexersDifferByKeyType()
    {
        var first = new Indexer(Int, [new Parameter("i", Int)], Public) { DeclarationNode = Node(20) };
        var second = new Indexer(Int, [new Parameter("s", fragment.Built.Type("String"))], Public) { DeclarationNode = Node(30) };

        Assert.False(OverloadSignature.Repeats(second, first));
    }

    [Fact]
    public void ConstructorsDifferByPassingMode()
    {
        var owner = fragment.Class("Crate");
        var first = GenericDefaultShapes.Constructor(owner, Int);
        var second = new Constructor("Crate", owner, [ByRef()], Public) { DeclarationNode = Node(30), DeclaringType = owner };

        Assert.False(OverloadSignature.Repeats(second, first));
    }

    private Parameter ByRef()
    {
        return new Parameter("a", Int, new ParameterModifier(false, true, OwnershipKind.Unrestricted));
    }
}