using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class AsyncMemberMeetingDecisionTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void ArgumentEvaluationRequiresTheStructLocationEvenForAReadOnlyBody(bool indexed, bool setter)
    {
        var meter = HandBuiltModel.Struct("Meter");
        var accessor = new PropertyAccessor { Body = setter ? HandBuiltModel.Block() : HandBuiltModel.Block(LifetimeFragments.Return(LifetimeFragments.Fresh(meter))) };
        object member = indexed
            ? new Indexer(meter, [new Parameter("i", meter)], default) { DeclaringType = meter, Getter = setter ? null : accessor, Setter = setter ? accessor : null }
            : new Property("Value", meter, default) { DeclaringType = meter, Getter = setter ? null : accessor, Setter = setter ? accessor : null };

        Assert.Equal(indexed || setter, AsyncAccessorReceiver.ForPromoted(member, accessor)!.HasCell);
    }

    [Fact]
    public void InheritedIndexerDispatchComparesStructDefinitions()
    {
        var owner = HandBuiltModel.Struct("Table");
        owner.TypeParametersList.Add(new TypeParameter("T", 0, owner.Scope, owner));
        var child = HandBuiltModel.Struct("Child");
        var element = HandBuiltModel.Class("Entry");
        var closed = new ConstructedType(owner, [element]);
        child.BaseType = closed;

        Assert.Null(AsyncAccessorReceiver.InheritedIndexerPosition(owner, closed));
        Assert.Contains("inherited from struct 'Table' on 'Child'", AsyncAccessorReceiver.InheritedIndexerPosition(owner, child));
    }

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