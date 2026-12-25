using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class InheritedPackedEmissionTests
{
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, false)]
    [InlineData(false, false, true)]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    [InlineData(true, true, true)]
    public void AnInheritedBodyWritesItsNestedComponentThroughThePackedReceiver(bool explicitlyThis, bool compound, bool accessor)
    {
        var numberType = new StructType("Int32", "Standard", null, null, null) { Modifiers = new MemberModifiers { IsIntrinsic = true } };
        var voidType = new HandBuiltModel().Type("Void");
        var ancestor = HandBuiltModel.Struct("Base");
        var packet = HandBuiltModel.Struct("Packet");
        packet.BaseType = ancestor;
        packet.PackedRegions.Add(new PackedRegion(HandBuiltModel.Node(), true, null, null));
        var inner = HandBuiltModel.Struct("Inner");
        var field = new Field("Part", inner, default, default) { DeclaringType = ancestor, DeclarationNode = HandBuiltModel.Node() };
        ancestor.FieldsList.Add(field);
        var number = new Field("Value", numberType, default, default) { DeclaringType = inner, DeclarationNode = HandBuiltModel.Node() };
        inner.FieldsList.Add(number);
        var root = explicitlyThis ? (Expression)new MemberAccessExpression(HandBuiltModel.Node(), new ThisExpression(HandBuiltModel.Node(), ancestor), field.Name, inner,
            member: new FieldResult(field, ancestor, [])) : new FieldReferenceExpression(HandBuiltModel.Node(), field);
        var target = new MemberAccessExpression(HandBuiltModel.Node(), root, number.Name, number.Type, member: new FieldResult(number, inner, []));
        var value = HandBuiltModel.Literal(numberType, 9L);
        var update = compound ? (Expression)new CompoundAssignmentExpression(HandBuiltModel.Node(), target, BinaryOperatorKind.Add, value, numberType, null, IncrementForm.None)
            : new AssignmentExpression(HandBuiltModel.Node(), target, value, numberType);
        var body = HandBuiltModel.Block(new ExpressionStatement(update));
        var method = new Method("Run", voidType, [], default) { DeclaringType = ancestor, Body = body };
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        if(accessor)
        {
            var getter = new PropertyAccessor { Body = body };
            var property = new Property("Read", numberType, default) { DeclaringType = ancestor, Getter = getter };
            AccessorEmitter.Emit(getter, property, false, false, writer, diagnostics, numberType, self: packet);
        }
        else
        {
            BodyEmitter.EmitMethodBody(method, body, writer, diagnostics, owner: packet);
        }

        Assert.False(diagnostics.HasErrors);
        Assert.Contains(PackedEmitter.PathName([field.Name, number.Name]), writer.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("Part.Value", writer.ToString(), StringComparison.Ordinal);
    }
}