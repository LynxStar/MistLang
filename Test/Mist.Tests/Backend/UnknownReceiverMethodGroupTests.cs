using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class UnknownReceiverMethodGroupTests
{
    private readonly DeclarationFragments fragment = new();

    [Fact]
    public void AGroupOfAReceiverClosedWithUnknownIsALambdaOverTheReceiverEvaluatedOnce()
    {
        var one = One(out var count);

        var written = Render(new ConstructedType(one, [UnknownType.Instance]), count);

        Assert.EndsWith("(__receiver => (__arg0) => __receiver.Count(__arg0)))(view)", written, StringComparison.Ordinal);
    }

    [Fact]
    public void AGroupOfAKnownReceiverStaysAMethodGroup()
    {
        var one = One(out var count);

        Assert.Equal("view.Count", Render(new ConstructedType(one, [fragment.Built.Type("String")]), count));
    }

    [Fact]
    public void AGroupReachedThroughACastToAKnownBaseKeepsTheCast()
    {
        var root = fragment.Class("Root");
        var hidden = DeclarationFragments.Method(root, "Count", fragment.Built.Type("Int32"), fragment.Built.Type("Int32"));
        var one = One(out _);
        one.BaseType = root;

        Assert.EndsWith("Root)view).Count", Render(new ConstructedType(one, [UnknownType.Instance]), hidden), StringComparison.Ordinal);
    }

    private ClassType One(out Method count)
    {
        var one = fragment.Class("One");
        _ = DeclarationFragments.Parameter(one, one.Scope, "S");
        count = DeclarationFragments.Method(one, "Count", fragment.Built.Type("Int32"), fragment.Built.Type("Int32"));
        return one;
    }

    private string Render(IMistType receiver, Method method)
    {
        var view = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("view", receiver));
        var integer = fragment.Built.Type("Int32");
        return BodyEmitter.Render(
            new FunctionReferenceExpression(HandBuiltModel.Node(), view, method, new FunctionType([integer], integer)), new DiagnosticBag());
    }
}