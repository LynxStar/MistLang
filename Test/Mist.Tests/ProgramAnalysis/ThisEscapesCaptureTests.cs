using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class ThisEscapesCaptureTests
{
    private readonly ClassType widget = HandBuiltModel.Class("Widget");
    private readonly ClassType integer = new HandBuiltModel().Type("Int32");

    [Theory]
    [InlineData(false, "External")]
    [InlineData(true, "Own")]
    public void AConstructorPublishingABareMethodReferenceIsFreshOnlyForAStaticMethod(bool isStatic, string expected)
    {
        var callback = new FunctionType([], integer);
        var read = new Method("Read", integer, [], new MemberModifiers { IsStatic = isStatic })
        {
            DeclaringType = widget,
            Body = HandBuiltModel.Block(new ReturnStatement(HandBuiltModel.Literal(integer, 1L), integer)),
        };
        widget.MethodsList.Add(read);
        var reference = new FunctionReferenceExpression(HandBuiltModel.Node(), null, read, callback);

        Assert.Equal(Enum.Parse<Origin>(expected), AllocationOrigin(Publish(reference)));
    }

    [Theory]
    [InlineData(false, "External")]
    [InlineData(true, "Own")]
    public void AConstructorPublishingALambdaIsNotFreshWhenItReadsAnInstanceField(bool isStatic, string expected)
    {
        var callback = new FunctionType([], integer);
        var lambda = new LambdaExpression(HandBuiltModel.Node(), [], ReadField(isStatic), null, false, callback);

        Assert.Equal(Enum.Parse<Origin>(expected), AllocationOrigin(Publish(lambda)));
    }

    [Theory]
    [InlineData(false, "External")]
    [InlineData(true, "Own")]
    public void AConstructorPublishingALambdaThatCallsALocalFunctionIsNotFreshWhenTheFunctionCapturesThis(bool isStatic, string expected)
    {
        var callback = new FunctionType([], integer);
        var read = new Method("Read", integer, [], default)
        {
            Body = HandBuiltModel.Block(new ReturnStatement(ReadField(isStatic), integer)),
        };
        var call = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), read), [], integer, read, []);
        var lambda = new LambdaExpression(HandBuiltModel.Node(), [], call, null, false, callback);

        Assert.Equal(Enum.Parse<Origin>(expected), AllocationOrigin(new LocalFunctionStatement(read, []), Publish(lambda)));
    }

    private FieldReferenceExpression ReadField(bool isStatic)
    {
        var field = new Field("Level", integer, OwnershipKind.Unrestricted, new MemberModifiers { IsStatic = isStatic }) { DeclaringType = widget };
        widget.FieldsList.Add(field);
        return new FieldReferenceExpression(HandBuiltModel.Node(), field);
    }

    private ExpressionStatement Publish(Expression callback)
    {
        var slot = new Field("LastCallback", callback.Type, OwnershipKind.Unrestricted, new MemberModifiers { IsStatic = true }) { DeclaringType = widget };
        widget.FieldsList.Add(slot);
        var target = new FieldReferenceExpression(HandBuiltModel.Node(), slot);
        return new ExpressionStatement(new AssignmentExpression(HandBuiltModel.Node(), target, callback, callback.Type));
    }

    private Origin AllocationOrigin(params Statement[] statements)
    {
        var constructor = new Constructor(widget.Name, widget, [], default) { DeclaringType = widget, Body = HandBuiltModel.Block(statements) };
        widget.ConstructorsList.Add(constructor);
        var allocation = new NewExpression(HandBuiltModel.Node(), widget, [], constructor, [], []);
        var body = HandBuiltModel.Block(new ExpressionStatement(allocation));
        var origins = new Origins(new FlowGraphs(), body, null, ScopeKind.Pure, keepsReceiver: new ThisEscapes().ConstructorRetention(ConstructorSignatures.Declarations([], [body])));
        return origins.Of(allocation);
    }
}