using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Backend;

public sealed partial class LocalLifetimeEmissionTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void AnInvocationCaptureRunsAfterEarlierOperandsAndBeforeAwaitAndAcquisition(bool nested, bool routed)
    {
        var node = HandBuiltModel.Node();
        var capture = Capture();
        var method = new Method("Relay", f.Int32, [new Parameter("value", f.Int32)], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = f.Sink,
        };
        var parameter = new TypeParameter("T", 0, new Scope(null), null)
        {
            DeclaringMethod = method,
            IsDependent = routed,
            Domain = routed ? (MistType)f.Int32 : null,
        };
        method.TypeParametersList.Add(parameter);
        using var routes = SlotRoutes.Enter(routed ? [parameter] : []);
        var callee = new MethodReferenceExpression(node, method, [routed ? capture.Value : CapturedType(capture)]);
        var call = new InvocationExpression(node, callee, [AwaitThenBump()], f.Int32, method, [f.Int32])
        {
            Captures = [capture],
        };
        Expression value = nested ? new BinaryExpression(node, f.Call(f.Risky), BinaryOperatorKind.Add, call, f.Int32) : call;

        var emitted = EmitCapturedInitializer(HandBuiltModel.Block(Declare(f.Local("result", f.Int32), value)));

        AssertCaptureAndReleaseOrder(emitted, preceding: nested);
        if(routed)
        {
            Assert.Contains("Relay(__e", emitted, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void InitializerCapturesFollowTheCallEvaluationOrder(bool otherFirst, bool witnessed)
    {
        var node = HandBuiltModel.Node();
        var routedPosition = otherFirst ? 1 : 0;
        var otherPosition = otherFirst ? 0 : 1;
        var routed = Capture("Size", routedPosition);
        var other = Capture("Other", otherPosition);
        var method = new Method("Relay", f.Int32, [new Parameter("value", f.Int32)], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = f.Sink,
        };
        var slot = new TypeParameter("N", routedPosition, new Scope(null), null)
        {
            DeclaringMethod = method,
            IsDependent = true,
            Domain = f.Int32,
        };
        var type = new TypeParameter("T", otherPosition, new Scope(null), null) { DeclaringMethod = method };
        method.TypeParametersList.AddRange(otherFirst ? [type, slot] : [slot, type]);
        var ring = CapturedType(other);
        var ringSlot = ((MemberType)ring.Definition).TypeParametersList[0];
        using var routes = SlotRoutes.Enter([slot, ringSlot]);
        using var witnesses = ClosingWitnesses.Enter(witnessed ? [type] : []);
        var callee = new MethodReferenceExpression(node, method, otherFirst ? [ring, routed.Value] : [routed.Value, ring]);
        var call = new InvocationExpression(node, callee, [AwaitThenBump()], f.Int32, method, [f.Int32])
        {
            Captures = otherFirst ? [other, routed] : [routed, other],
        };

        var emitted = EmitCapturedInitializer(HandBuiltModel.Block(Declare(f.Local("result", f.Int32), call)));

        AssertCaptureAndReleaseOrder(emitted, preceding: false);
        var sizeRead = emitted.IndexOf("source.Size", StringComparison.Ordinal);
        var otherRead = emitted.IndexOf("source.Other", StringComparison.Ordinal);
        var awaitSite = emitted.IndexOf("await pending", StringComparison.Ordinal);
        Assert.True(otherRead >= 0 && (witnessed ? sizeRead < otherRead && otherRead < awaitSite : otherRead < sizeRead), emitted);
        Assert.Equal(otherRead, emitted.LastIndexOf("source.Other", StringComparison.Ordinal));
        Assert.Matches(@"var (?<saved>__e\d+) = source\.Size;[\s\S]*Relay<Probe.Ring>\(\k<saved>,", emitted);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnInitializerReadsTheCallReceiverBeforeTheHiddenArgument(bool hasPrelude)
    {
        var node = HandBuiltModel.Node();
        var routed = Capture();
        var other = Capture("Other", 1);
        var source = ((MemberAccessExpression)routed.Initializer).Receiver;
        var target = HandBuiltModel.Class("Target");
        var field = new Field("Current", target, default, default) { DeclaringType = (MemberType)source.Type };
        var receiver = new MemberAccessExpression(node, source, field.Name, target, member: new FieldResult(field, source.Type, []));
        var method = new Method("Relay", f.Int32, [new Parameter("value", f.Int32)], default) { DeclaringType = target };
        var slot = new TypeParameter("N", 0, new Scope(null), null)
        {
            DeclaringMethod = method,
            IsDependent = true,
            Domain = f.Int32,
        };
        method.TypeParametersList.Add(slot);
        if(hasPrelude)
        {
            method.TypeParametersList.Add(new TypeParameter("T", 1, new Scope(null), null) { DeclaringMethod = method });
        }

        using var routes = SlotRoutes.Enter([slot]);
        var callee = new MemberAccessExpression(node, receiver, method.Name, f.Int32,
            typeArguments: hasPrelude ? [routed.Value, CapturedType(other)] : [routed.Value]);
        var call = new InvocationExpression(node, callee, [AwaitThenBump()], f.Int32, method, [f.Int32])
        {
            Captures = hasPrelude ? [routed, other] : [routed],
        };

        var emitted = EmitCapturedInitializer(HandBuiltModel.Block(Declare(f.Local("result", f.Int32), call)));

        AssertCaptureAndReleaseOrder(emitted, preceding: false);
        var receiverRead = emitted.IndexOf("source.Current", StringComparison.Ordinal);
        var sizeRead = emitted.IndexOf("source.Size", StringComparison.Ordinal);
        var preludeRead = emitted.IndexOf("source.Other", StringComparison.Ordinal);
        Assert.True(receiverRead >= 0 && receiverRead < sizeRead && (!hasPrelude || (preludeRead >= 0 && preludeRead < receiverRead)), emitted);
        Assert.Equal(receiverRead, emitted.LastIndexOf("source.Current", StringComparison.Ordinal));
        Assert.Matches(@"(?<receiver>__e\d+) = source\.Current;[\s\S]*\k<receiver>\.Relay", emitted);
    }

    [Fact]
    public void ADeclarationCaptureRunsBeforeTheInitializerOperands()
    {
        var node = HandBuiltModel.Node();
        var capture = Capture();
        var ring = CapturedType(capture);
        var tuple = f.Model.Interner.GetOrCreateTupleType([ring, f.Int32]);
        var initializer = new TupleLiteralExpression(node, [Ref(f.Local("ring", ring)), AwaitThenBump()], [null, null], tuple);
        var declaration = new LocalDeclarationStatement(f.Local("result", tuple), initializer) { Captures = [capture] };

        var emitted = EmitCapturedInitializer(HandBuiltModel.Block(declaration));

        AssertCaptureAndReleaseOrder(emitted, preceding: false);
    }

    private static string EmitCapturedInitializer(Block body)
    {
        using var plan = LifetimeLowering.Enter(LifetimePlan.Empty);
        return Emitted(body);
    }

    private SlotCapture Capture(string member = "Size", int ordinal = 0)
    {
        var source = Ref(f.Local("source", HandBuiltModel.Class("CaptureSource")));
        var read = new MemberAccessExpression(HandBuiltModel.Node(), source, member, f.Int32);
        return new SlotCapture($"source.{member}", f.Int32, f.Int32, read, ordinal);
    }

    private ConstructedType CapturedType(SlotCapture capture)
    {
        var ring = HandBuiltSlots.Generic(HandBuiltModel.Class("Ring<>"), "N", f.Int32);
        return f.Model.Interner.GetOrCreateConstructedType(ring, [capture.Value]);
    }

    private BinaryExpression AwaitThenBump()
    {
        return new BinaryExpression(HandBuiltModel.Node(), Drop(f.Local("pending", f.Task)), BinaryOperatorKind.Add, BumpTemporary(), f.Int32);
    }

    private static void AssertCaptureAndReleaseOrder(string emitted, bool preceding)
    {
        var first = emitted.IndexOf("Risky()", StringComparison.Ordinal);
        var capture = emitted.IndexOf("source.Size", StringComparison.Ordinal);
        var awaitSite = emitted.IndexOf("await pending", StringComparison.Ordinal);
        var storage = emitted.IndexOf("Lease __e", StringComparison.Ordinal);
        var bump = emitted.IndexOf(".Bump()", StringComparison.Ordinal);
        var drop = emitted.IndexOf(".Drop();", StringComparison.Ordinal);
        Assert.True(capture >= 0 && capture < awaitSite && awaitSite < storage && storage < bump && bump < drop, emitted);
        Assert.True(!preceding || (first >= 0 && first < capture), emitted);
        Assert.Equal(capture, emitted.LastIndexOf("source.Size", StringComparison.Ordinal));
        Assert.Equal(drop, emitted.LastIndexOf(".Drop();", StringComparison.Ordinal));
    }
}