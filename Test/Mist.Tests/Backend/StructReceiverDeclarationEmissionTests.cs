using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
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

    [Fact]
    public void APromotedExtensionCannotCarryItsImplicitStructReceiver()
    {
        var built = new HandBuiltModel();
        var type = HandBuiltModel.OwnedStruct("Gauge");
        var block = new ExtensionBlock("self", "", new Scope(null), new ExtensionBlockDeclarationNode())
        {
            CarrierName = "GaugeExtensions",
            ResolvedReceiverType = type,
            Receiver = new LocalVariable("self", type) { IsReceiver = true },
        };
        var method = new Method("Touch", built.Type("Int32"), [], default) { DeclaringBlock = block, Body = HandBuiltModel.Block() };
        block.MethodsList.Add(method);
        built.Model.TaskDrops.RecordDrop(method);
        var diagnostics = new DiagnosticBag();
        var any = false;
        using var signatures = StructReceivers.Enter(For(method, ThisTier.Borrowed));
        using var promotion = AsyncPromotion.Enter(built.Model);

        ExtensionBlockEmitter.Emit(block, new CSharpWriter(), diagnostics, ref any);

        Assert.Equal(BackendDiagnostics.AsyncLenderUnavailable.Number, Assert.Single(diagnostics.ToImmutableArray()).Number);
    }

    [Fact]
    public void AnAsyncLocalFunctionCannotCarryItsStructReceiver()
    {
        var type = HandBuiltModel.OwnedStruct("Gauge");
        var integer = new HandBuiltModel().Type("Int32");
        var field = OwnedSlotFragments.Hold(type, "N", integer);
        var access = OwnedSlotFragments.Access(new ThisExpression(HandBuiltModel.Node(), type), field);
        var step = new Method("Step", integer, [], new MemberModifiers { IsAsync = true })
        {
            Body = HandBuiltModel.Block(new ReturnStatement(access, integer)),
        };
        var body = HandBuiltModel.Block(new LocalFunctionStatement(step, []));
        var method = new Method("Run", integer, [], default) { DeclaringType = type, Body = body };
        var diagnostics = new DiagnosticBag();
        using var signatures = StructReceivers.Enter(For(step, ThisTier.Borrowed));
        using var lifetimes = LifetimeLowering.Enter(LifetimePlan.Empty);

        BodyEmitter.EmitMethodBody(method, body, new CSharpWriter(), diagnostics, owner: type);

        var diagnostic = Assert.Single(diagnostics.ToImmutableArray());
        Assert.Equal(BackendDiagnostics.AsyncLenderUnavailable.Number, diagnostic.Number);
        Assert.Equal(new EnumValue("its implicit struct receiver is passed by reference"), diagnostic.Arguments[1]);
    }

    [Theory]
    [InlineData(ThisTier.Borrowed, true, false, "ref")]
    [InlineData(ThisTier.ReadonlyRef, true, true, "in")]
    [InlineData(ThisTier.None, false, false, "ref")]
    [InlineData(ThisTier.None, false, true, "in")]
    [InlineData(ThisTier.None, true, false, "ref")]
    [InlineData(ThisTier.None, true, true, "in")]
    public void ALocalFunctionCarriesItsStructReceiver(ThisTier level, bool owned, bool readOnly, string passing)
    {
        var type = owned ? HandBuiltModel.OwnedStruct("Gauge") : HandBuiltModel.Struct("Gauge");
        var result = new HandBuiltModel().Type("Int32");
        var field = OwnedSlotFragments.Hold(type, "N", result);
        var access = OwnedSlotFragments.Access(new ThisExpression(HandBuiltModel.Node(), type), field);
        Statement reached = !readOnly
            ? OwnedSlotFragments.Run(OwnedSlotFragments.Assign(access, HandBuiltModel.Literal(result, 1L)))
            : new ReturnStatement(access, result);
        var step = new Method("Step", readOnly ? result : new HandBuiltModel().Type("Void"), [], default)
        {
            Body = HandBuiltModel.Block(reached),
        };
        var body = HandBuiltModel.Block(new LocalFunctionStatement(step, []), OwnedSlotFragments.Run(CloneFragments.Call(step, null, 0)));
        var method = new Method("Run", new HandBuiltModel().Type("Void"), [], default) { DeclaringType = type, Body = body };
        var writer = new CSharpWriter();
        using var signatures = StructReceivers.Enter(For(step, level, readOnly));

        BodyEmitter.EmitMethodBody(method, body, writer, new DiagnosticBag(), owner: type);

        var emitted = writer.ToString();
        Assert.Contains($"Step({passing} {TypeNameEmitter.Emit(type)} @this)", emitted, StringComparison.Ordinal);
        Assert.Contains("@this.N", emitted, StringComparison.Ordinal);
        Assert.Contains($"Step({passing} this);", emitted, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, false, "Gauge<T>")]
    [InlineData(true, false, "Gauge<TT>")]
    [InlineData(false, true, "Probe.Outer<U>.Gauge<T>")]
    public void ALocalFunctionSpellsItsGenericStructsReceiverWithTheStructsOwnParameters(bool dependent, bool nested, string expected)
    {
        var integer = new HandBuiltModel().Type("Int32");
        var outer = nested ? HandBuiltModel.Class("Outer<>") : null;
        outer?.TypeParametersList.Add(new TypeParameter("U", 0, outer.Scope, outer));
        var type = new StructType("Gauge<>", "Probe", new Scope(null), outer, null);
        var parameter = new TypeParameter("T", 0, type.Scope, type) { IsDependent = dependent, Domain = dependent ? (MistType)integer : null };
        type.TypeParametersList.Add(parameter);
        var access = OwnedSlotFragments.Access(new ThisExpression(HandBuiltModel.Node(), type), OwnedSlotFragments.Hold(type, "N", integer));
        var step = new Method("Step", new HandBuiltModel().Type("Void"), [], default)
        {
            Body = HandBuiltModel.Block(OwnedSlotFragments.Run(OwnedSlotFragments.Assign(access, HandBuiltModel.Literal(integer, 1L)))),
        };
        var body = HandBuiltModel.Block(new LocalFunctionStatement(step, []));
        var method = new Method("Run", new HandBuiltModel().Type("Void"), [], default) { DeclaringType = type, Body = body };
        var writer = new CSharpWriter();
        using var signatures = StructReceivers.Enter(For(step, ThisTier.None));
        using var routes = SlotRoutes.Enter(dependent ? [parameter] : []);
        using var anchors = SlotAnchors.Enter([]);

        BodyEmitter.EmitMethodBody(method, body, writer, new DiagnosticBag(), owner: type);

        Assert.Matches($@"Step\(ref (Probe\.)?{System.Text.RegularExpressions.Regex.Escape(expected)} @this\)", writer.ToString());
    }

    [Fact]
    public void ALocalFunctionForwardsTheCurrentReceiverWhenCallingAnotherLocalFunction()
    {
        var type = HandBuiltModel.Struct("Gauge");
        var model = new HandBuiltModel();
        var result = model.Type("Int32");
        var nothing = model.Type("Void");
        var field = OwnedSlotFragments.Hold(type, "N", result);
        var access = OwnedSlotFragments.Access(new ThisExpression(HandBuiltModel.Node(), type), field);
        var write = OwnedSlotFragments.Run(OwnedSlotFragments.Assign(access, HandBuiltModel.Literal(result, 1L)));
        var step = new Method("Step", nothing, [], default) { Body = HandBuiltModel.Block(write) };
        var forward = new Method("Forward", nothing, [], default)
        {
            Body = HandBuiltModel.Block(OwnedSlotFragments.Run(CloneFragments.Call(step, null, 0))),
        };
        var unrelated = new Method("Unrelated", nothing, [], default) { Body = HandBuiltModel.Block() };
        var body = HandBuiltModel.Block(new LocalFunctionStatement(forward, []), new LocalFunctionStatement(step, []),
            new LocalFunctionStatement(unrelated, []), OwnedSlotFragments.Run(CloneFragments.Call(forward, null, 0)),
            OwnedSlotFragments.Run(CloneFragments.Call(unrelated, null, 0)));
        var method = new Method("Run", nothing, [], default) { DeclaringType = type, Body = body };
        using var signatures = StructReceivers.Enter(Signatures.Empty);
        var writer = new CSharpWriter();

        BodyEmitter.EmitMethodBody(method, body, writer, new DiagnosticBag(), owner: type);

        var emitted = writer.ToString();
        Assert.Contains($"Forward(ref {TypeNameEmitter.Emit(type)} @this)", emitted, StringComparison.Ordinal);
        Assert.Contains("Step(ref @this);", emitted, StringComparison.Ordinal);
        Assert.Contains("Forward(ref this);", emitted, StringComparison.Ordinal);
        Assert.Contains("void Unrelated()", emitted, StringComparison.Ordinal);
        Assert.Contains("Unrelated();", emitted, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("readonly owned struct", "ref (new Point[] { value })[0]")]
    [InlineData("owned struct", "ref value")]
    [InlineData("linear struct", "ref value")]
    public void AClosedCarrierCallUsesTheOpenDeclarationCallingConvention(string shape, string argument)
    {
        var holder = HandBuiltModel.Class("Holder");
        var ticket = LendingConventionTests.Type(shape);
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

        Assert.Equal($"HolderExtensions.Read(self, {argument})", BodyEmitter.Render(call, new DiagnosticBag()));
    }

    private static Signatures For(Method method, ThisTier level, bool readOnly = false)
    {
        return new Signatures(new Dictionary<object, MemberSignature> { [method] = MemberSignature.Nothing with { Level = level, Readonly = readOnly } },
            new Dictionary<object, MemberSignature>(), new Dictionary<object, MemberSignature>());
    }
}