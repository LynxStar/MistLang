using Mist.ProgramAnalysis;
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

        Assert.Equal(leaks, ThisEscapes.Leaks(caller));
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

        Assert.Equal(leaks, ThisEscapes.Leaks(extension));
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

        Assert.Equal(leaks, ThisEscapes.LeaksReceiver(getter, self));
    }

    private Method Method(string name, params Statement[] statements)
    {
        var method = new Method(name, integer, [], default) { DeclaringType = widget, Body = HandBuiltModel.Block(statements) };
        widget.MethodsList.Add(method);
        return method;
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