using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using Mist.Tests.ProgramAnalysis;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class BorrowReceiverEmissionTests
{
    [Theory]
    [InlineData("readonly owned struct", false, "ref (new Point[] { this })[0]")]
    [InlineData("owned struct", true, "ref (new Gauge[] { this })[0]")]
    [InlineData("owned struct", false, "ref this")]
    public void AGenericBorrowUsesTheEmittedReceiversWritability(string shape, bool emitReadonly, string argument)
    {
        var owner = (StructType)LendingConventionTests.Type(shape);
        var receiver = new ThisExpression(HandBuiltModel.Node(), owner);
        var call = Show(receiver);
        var method = new Method("Run", call.Type, [], default)
        {
            DeclaringType = owner,
            Body = HandBuiltModel.Block(Return(call)),
        };
        var writer = new CSharpWriter();

        MethodEmitter.Emit(method, emitReadonly, writer, new DiagnosticBag(), owner);

        Assert.Contains($"({argument})", writer.ToString());
    }

    [Theory]
    [InlineData(true, false, "ref (new int[] { this.Value })[0]")]
    [InlineData(false, false, "ref (new int[] { this.Value })[0]")]
    [InlineData(true, true, "ref (new Gauge[] { this.Value })[0]")]
    [InlineData(false, true, "ref this.Value")]
    public void AnAccessorBorrowsItsFieldThroughTheEmittedReceiver(bool readOnly, bool mutable, string argument)
    {
        var owner = HandBuiltModel.OwnedStruct("Holder");
        var integer = new HandBuiltModel().Type("Int32");
        var field = new Field("Value", mutable ? LendingConventionTests.Type("owned struct") : integer, default, default) { DeclaringType = owner };
        var property = new Property("Answer", integer, default) { DeclaringType = owner };
        var getter = new PropertyAccessor { ExpressionBody = Show(Ref(field)) };
        var writer = new CSharpWriter();

        AccessorEmitter.Emit(getter, property, false, readOnly, writer, new DiagnosticBag(), integer);

        Assert.Contains($"({argument})", writer.ToString());
    }

    [Fact]
    public void ALocalFunctionBorrowsItsInParameterThroughATemporary()
    {
        var owner = HandBuiltModel.OwnedStruct("Gauge");
        var call = Show(new ThisExpression(HandBuiltModel.Node(), owner));
        var local = new Method("Read", call.Type, [], default) { Body = HandBuiltModel.Block(Return(call)) };
        var body = HandBuiltModel.Block(new LocalFunctionStatement(local, []));
        var method = new Method("Run", new HandBuiltModel().Type("Void"), [], default) { DeclaringType = owner, Body = body };
        using var signatures = StructReceivers.Enter(new Signatures(
            new Dictionary<object, MemberSignature> { [local] = MemberSignature.Nothing with { Level = ThisTier.ReadonlyRef } },
            new Dictionary<object, MemberSignature>(), new Dictionary<object, MemberSignature>()));
        var writer = new CSharpWriter();

        MethodEmitter.Emit(method, false, writer, new DiagnosticBag(), owner);

        Assert.Contains("Read(in Gauge @this)", writer.ToString());
        Assert.Contains("(ref (new Gauge[] { @this })[0])", writer.ToString());
    }

    private static InvocationExpression Show(Expression argument)
    {
        var node = HandBuiltModel.Node();
        var open = (TypeParameter)LendingConventionTests.Type("owned type parameter");
        var parameter = LendingConventionTests.Declared(open, "borrowed");
        var sink = HandBuiltModel.Class("Sink");
        var method = new Method("Show", new HandBuiltModel().Type("Int32"), [parameter], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = sink,
            TypeParametersList = { open },
        };
        var access = new MemberAccessExpression(node, new TypeReferenceExpression(node, sink), method.Name, method.ReturnType);
        return new InvocationExpression(node, access, [argument], method.ReturnType, method, [argument.Type]);
    }
}