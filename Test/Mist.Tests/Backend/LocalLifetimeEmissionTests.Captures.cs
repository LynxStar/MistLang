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

    private SlotCapture Capture()
    {
        var source = Ref(f.Local("source", HandBuiltModel.Class("CaptureSource")));
        var read = new MemberAccessExpression(HandBuiltModel.Node(), source, "Size", f.Int32);
        return new SlotCapture("source.Size", f.Int32, f.Int32, read, 0);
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