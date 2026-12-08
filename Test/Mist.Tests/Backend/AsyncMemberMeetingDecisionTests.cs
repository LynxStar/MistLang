using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class AsyncMemberMeetingDecisionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AwaitableShapeFollowsTheDeclarationForMethodsAndAccessors(bool suspends)
    {
        var type = HandBuiltModel.Struct("Meter");
        var method = new Method("Read", type, [], default);
        var closed = new Method("Read", type, [], default) { SourceDeclaration = method };
        var accessor = new PropertyAccessor();
        var promoted = suspends ? new HashSet<object> { method, accessor } : [];

        Assert.Equal(suspends, AsyncPromotion.EmitsAsync(closed, promoted));
        Assert.Equal(suspends, AsyncPromotion.EmitsAsync(accessor, promoted));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ARefReturningPropertyNamesStorageEvenOnAComputedReceiver(bool byRef)
    {
        var type = HandBuiltModel.Struct("Meter");
        var property = new Property("Current", type, new MemberModifiers { IsRef = byRef });
        var access = new ExtensionPropertyAccessExpression(HandBuiltModel.Node(), LifetimeFragments.Fresh(type), property, "Extensions", type);

        Assert.Equal(byRef, AsyncReceiverStorage.Location(access) == access);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheAsyncConstructorTakesTheLocationOfBothRefDirections(bool readOnly)
    {
        var type = HandBuiltModel.Struct("Meter");
        var parameter = new Parameter("value", type, new ParameterModifier(readOnly, true, default, readOnly ? ByRefDirection.In : ByRefDirection.Ref));
        var method = new Constructor("Meter", type, [parameter], new MemberModifiers { IsAsync = true }) { Body = HandBuiltModel.Block() };

        Assert.True(AsyncLentLocations.TakesCell(method, parameter));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OnlyTheAccessorBodyThatWritesInlineStorageRequiresACell(bool writes)
    {
        var type = HandBuiltModel.Struct("Meter");
        var field = new Field("N", type, OwnershipKind.Unrestricted, default) { DeclaringType = type };
        var read = LifetimeFragments.Ref(field);
        Expression expression = writes ? new AssignmentExpression(read.Node, read, LifetimeFragments.Fresh(type), type) : read;
        var body = HandBuiltModel.Block(LifetimeFragments.Return(expression));

        Assert.Equal(writes, AsyncStructReceiver.RequiresLocation(type, default, body, mayAlias: false));
    }
}