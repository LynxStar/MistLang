using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class ThisEscapesTests
{
    private readonly HandBuiltModel model = new();
    private readonly ClassType widget = HandBuiltModel.Class("Widget");
    private readonly StructType token = HandBuiltModel.Struct("Token");
    private readonly ClassType integer;
    private readonly Field level;

    public ThisEscapesTests()
    {
        integer = model.Type("Int32");
        level = new Field("Level", integer, OwnershipKind.Unrestricted, default) { DeclaringType = widget };
        widget.FieldsList.Add(level);
    }

    [Theory]
    [InlineData("Token", false, false)]
    [InlineData("Widget", false, true)]
    [InlineData("Token", true, true)]
    public void APureCalleeIsTrustedUnreadOnlyWhenNeitherItsResultNorARefParameterCanCarryThis(string returns, bool refParameter, bool leaks)
    {
        List<Parameter> parameters = refParameter ? [new Parameter("slot", integer, new ParameterModifier(false, true, OwnershipKind.Unrestricted))] : [];
        var get = new Method("Get", returns == "Widget" ? widget : token, parameters, new MemberModifiers { IsPure = true })
        {
            DeclaringType = widget,
            Body = HandBuiltModel.Block(new ExpressionStatement(This())),
        };
        var caller = Method("Caller", new ExpressionStatement(new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), get), [], get.ReturnType, get, null)));

        Assert.Equal(leaks, new ThisEscapes().Leaks(caller));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void AnExtensionMembersReceiverIsItsThis(bool onlyReadThrough, bool leaks)
    {
        var self = new LocalVariable("self", widget) { IsReceiver = true };
        var block = new ExtensionBlock("self", "Probe", new Scope(null), null) { Receiver = self };
        Expression used = onlyReadThrough
            ? new MemberAccessExpression(HandBuiltModel.Node(), Ref(self), "Level", integer, member: new FieldResult(level, widget, []))
            : Ref(self);
        var extension = new Method("Touch", integer, [], default) { DeclaringBlock = block, Body = HandBuiltModel.Block(new ExpressionStatement(used)) };

        Assert.Equal(leaks, new ThisEscapes().Leaks(extension));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void AnExtensionAccessorLeaksTheReceiverItIsGiven(bool onlyReadThrough, bool leaks)
    {
        var self = new LocalVariable("self", widget) { IsReceiver = true };
        Expression used = onlyReadThrough
            ? new MemberAccessExpression(HandBuiltModel.Node(), Ref(self), "Level", integer, member: new FieldResult(level, widget, []))
            : Ref(self);
        var getter = new PropertyAccessor { Body = HandBuiltModel.Block(new ExpressionStatement(used)) };

        Assert.Equal(leaks, new ThisEscapes().LeaksReceiver(getter, self));
    }

    [Fact]
    public void AnAccessorDoesNotReuseAnotherCompilationsAnswer()
    {
        var self = new LocalVariable("self", widget) { IsReceiver = true };
        var other = new LocalVariable("other", widget) { IsReceiver = true };
        var getter = new PropertyAccessor { Body = HandBuiltModel.Block(new ExpressionStatement(Ref(self))) };

        Assert.True(new FlowGraphs().ReceiverEscapes.LeaksReceiver(getter, self));
        Assert.False(new FlowGraphs().ReceiverEscapes.LeaksReceiver(getter, other));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void AConstructorCallingAnExtensionMethodOnThisLeaksWhatTheExtensionDoesWithItsReceiver(bool onlyReadThrough, bool leaks)
    {
        var (block, self) = Block();
        var touch = new Method("Touch", integer, [], default) { DeclaringBlock = block, Body = HandBuiltModel.Block(new ExpressionStatement(Used(self, onlyReadThrough))) };

        Assert.Equal(leaks, new ThisEscapes().Leaks(Constructor(false, OnThis(touch))));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void AClosedExtensionMethodIsJudgedByTheDeclarationItWasClosedFrom(bool onlyReadThrough, bool leaks)
    {
        var (block, self) = Block();
        var declaration = new Method("Touch", integer, [], default) { DeclaringBlock = block, Body = HandBuiltModel.Block(new ExpressionStatement(Used(self, onlyReadThrough))) };
        var closed = new Method("Touch", integer, [], default) { ClosedBlock = block, SourceDeclaration = declaration };

        Assert.Equal(leaks, new ThisEscapes().Leaks(Constructor(false, OnThis(closed))));
    }

    [Theory]
    [InlineData(true, true, false)]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    public void AConstructorReadingAnExtensionPropertyOnThisLeaksWhatItsAccessorDoesWithTheReceiver(bool inBlock, bool onlyReadThrough, bool leaks)
    {
        var (block, self) = Block();
        var getter = new PropertyAccessor { Body = HandBuiltModel.Block(new ExpressionStatement(Used(self, onlyReadThrough))) };
        var shown = new Property("Shown", integer, default) { DeclaringBlock = block, Getter = getter };
        var read = new ExtensionPropertyAccessExpression(HandBuiltModel.Node(), This(), shown, "WidgetExtensions", integer) { Block = inBlock ? block : null };

        Assert.Equal(leaks, new ThisEscapes().Leaks(Constructor(false, new ExpressionStatement(read))));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void APureConstructorIsTrustedUnread(bool pure, bool leaks)
    {
        Assert.Equal(leaks, new ThisEscapes().Leaks(Constructor(pure, new ExpressionStatement(This()))));
    }

    private Method Method(string name, params Statement[] statements)
    {
        var method = new Method(name, integer, [], default) { DeclaringType = widget, Body = HandBuiltModel.Block(statements) };
        widget.MethodsList.Add(method);
        return method;
    }

    private Constructor Constructor(bool pure, params Statement[] statements)
    {
        var made = new Constructor("Widget", widget, [], new MemberModifiers { IsPure = pure }) { DeclaringType = widget, Body = HandBuiltModel.Block(statements) };
        widget.ConstructorsList.Add(made);
        return made;
    }

    private (ExtensionBlock Block, LocalVariable Self) Block()
    {
        var self = new LocalVariable("self", widget) { IsReceiver = true };
        return (new ExtensionBlock("self", "Probe", new Scope(null), null) { Receiver = self }, self);
    }

    private Expression Used(LocalVariable self, bool onlyReadThrough)
    {
        return onlyReadThrough
            ? new MemberAccessExpression(HandBuiltModel.Node(), Ref(self), "Level", integer, member: new FieldResult(level, widget, []))
            : Ref(self);
    }

    private ExpressionStatement OnThis(Method extension)
    {
        return new ExpressionStatement(new InvocationExpression(HandBuiltModel.Node(), new MemberAccessExpression(HandBuiltModel.Node(), This(), extension.Name, integer), [], integer, extension, null));
    }

    private ThisExpression This()
    {
        return new ThisExpression(HandBuiltModel.Node(), widget);
    }

    private static LocalReferenceExpression Ref(LocalVariable local)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), local);
    }
}