using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using Mist.Tests.ProgramAnalysis;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class StructReceiverDeclarationEmissionTests
{
    [Theory]
    [InlineData(ThisTier.Borrowed, "ref ")]
    [InlineData(ThisTier.ReadonlyRef, "")]
    public void ACarrierDeclaresItsReceiverAtTheStipulatedLevel(ThisTier level, string passing)
    {
        var type = HandBuiltModel.OwnedStruct("Gauge");
        var block = new ExtensionBlock("self", "", new Scope(null), new ExtensionBlockDeclarationNode())
        {
            CarrierName = "GaugeExtensions",
            ResolvedReceiverType = type,
            Receiver = new LocalVariable("self", type) { IsReceiver = true },
        };
        var method = new Method("Tick", new HandBuiltModel().Type("Void"), [], default) { DeclaringBlock = block };
        block.MethodsList.Add(method);
        var writer = new CSharpWriter();
        var any = false;
        using var signatures = StructReceivers.Enter(For(method, level));

        ExtensionBlockEmitter.Emit(block, writer, new DiagnosticBag(), ref any);

        Assert.Contains($"Tick(this {passing}{TypeNameEmitter.Emit(type)} self)", writer.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(ThisTier.Borrowed, "ref")]
    [InlineData(ThisTier.ReadonlyRef, "in")]
    public void ALocalFunctionTakesItsStructReceiverAtTheStipulatedLevel(ThisTier level, string passing)
    {
        var type = HandBuiltModel.OwnedStruct("Gauge");
        var result = new HandBuiltModel().Type("Int32");
        var field = OwnedSlotFragments.Hold(type, "N", result);
        var access = OwnedSlotFragments.Access(new ThisExpression(HandBuiltModel.Node(), type), field);
        Statement reached = level == ThisTier.Borrowed
            ? OwnedSlotFragments.Run(OwnedSlotFragments.Assign(access, HandBuiltModel.Literal(result, 1L)))
            : new ReturnStatement(access, result);
        var step = new Method("Step", level == ThisTier.Borrowed ? new HandBuiltModel().Type("Void") : result, [], default)
        {
            Body = HandBuiltModel.Block(reached),
        };
        var body = HandBuiltModel.Block(new LocalFunctionStatement(step, []), OwnedSlotFragments.Run(CloneFragments.Call(step, null, 0)));
        var method = new Method("Run", new HandBuiltModel().Type("Void"), [], default) { DeclaringType = type, Body = body };
        var writer = new CSharpWriter();
        using var signatures = StructReceivers.Enter(For(step, level));

        BodyEmitter.EmitMethodBody(method, body, writer, new DiagnosticBag(), owner: type);

        var emitted = writer.ToString();
        Assert.Contains($"Step({passing} {TypeNameEmitter.Emit(type)} @this)", emitted, StringComparison.Ordinal);
        Assert.Contains("@this.N", emitted, StringComparison.Ordinal);
        Assert.Contains($"Step({passing} this);", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void AClosedCarrierCallUsesTheOpenDeclarationCallingConvention()
    {
        var holder = HandBuiltModel.Class("Holder");
        var ticket = LendingConventionTests.Type("linear struct");
        var receiver = new LocalVariable("self", holder) { IsReceiver = true };
        var block = new ExtensionBlock("self", "", new Scope(null), new ExtensionBlockDeclarationNode())
        {
            CarrierName = "HolderExtensions",
            ResolvedReceiverType = holder,
            Receiver = receiver,
        };
        var returns = new HandBuiltModel().Type("Void");
        var parameter = LendingConventionTests.Declared(LendingConventionTests.Type("owned type parameter"), "borrowed");
        var declared = new Method("Read", returns, [parameter], default) { DeclaringBlock = block };
        var closed = new Method("Read", returns, [LendingConventionTests.Declared(ticket, "borrowed")], default)
        {
            DeclaringBlock = block,
            SourceDeclaration = declared,
        };
        var call = CloneFragments.Call(closed, CloneFragments.Ref(receiver), 0, CloneFragments.Ref(new LocalVariable("value", ticket)));

        Assert.Equal("HolderExtensions.Read(self, value)", BodyEmitter.Render(call, new DiagnosticBag()));
    }

    private static Signatures For(Method method, ThisTier level)
    {
        return new Signatures(new Dictionary<object, MemberSignature> { [method] = MemberSignature.Nothing with { Level = level } },
            new Dictionary<object, MemberSignature>(), new Dictionary<object, MemberSignature>());
    }
}