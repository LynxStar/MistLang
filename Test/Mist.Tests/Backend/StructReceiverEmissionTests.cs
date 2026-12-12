using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class StructReceiverEmissionTests
{
    [Theory]
    [InlineData(ThisTier.Borrowed, "ref ")]
    [InlineData(ThisTier.Frozen, "")]
    public void ExplicitAndSiblingCallsPassTheSameReceiver(ThisTier level, string keyword)
    {
        var type = HandBuiltModel.OwnedStruct("Gauge");
        var receiver = new LocalVariable("self", type) { IsReceiver = true };
        var block = new ExtensionBlock("self", "", new Scope(null), new ExtensionBlockDeclarationNode())
        {
            CarrierName = "GaugeExtensions",
            ResolvedReceiverType = type,
            Receiver = receiver,
        };
        var method = new Method("Tick", new HandBuiltModel().Type("Void"), [], default) { DeclaringBlock = block };
        var explicitCall = CloneFragments.Call(method, CloneFragments.Ref(receiver), 0);
        var bareCall = CloneFragments.Call(method, null, 0);
        var diagnostics = new DiagnosticBag();
        using var signatures = StructReceivers.Enter(For(method, level));
        using var inside = ReceiverSpelling.EnterExtension(block);

        Assert.Equal($"global::GaugeExtensions.Tick({keyword}self)", BodyEmitter.Render(explicitCall, diagnostics));
        Assert.Equal($"global::GaugeExtensions.Tick({keyword}self)", BodyEmitter.Render(bareCall, diagnostics));
    }

    [Fact]
    public void ASequencedSwitchReceiverLendsTheSelectedArmToTheCarrier()
    {
        var node = HandBuiltModel.Node();
        var built = new HandBuiltModel();
        var boolean = built.Type("Boolean");
        var unit = new StructType("Void", "Standard", null, null, null) { Assembly = built.Model.AddStandardAssembly() };
        var type = HandBuiltModel.OwnedStruct("Gauge");
        var block = new ExtensionBlock("self", "", new Scope(null), new ExtensionBlockDeclarationNode())
        {
            CarrierName = "GaugeExtensions",
            ResolvedReceiverType = type,
            Receiver = new LocalVariable("self", type) { IsReceiver = true },
        };
        var tick = new Method("Tick", unit, [], default) { DeclaringBlock = block };
        var home = HandBuiltModel.Class("Probe");
        var effect = new Method("Effect", unit, [], new MemberModifiers { IsStatic = true }) { DeclaringType = home };
        var storage = new Method("Storage", type, [new Parameter("unit", unit)], new MemberModifiers { IsStatic = true, IsRef = true }) { DeclaringType = home };
        var run = new InvocationExpression(node, new MethodReferenceExpression(node, effect), [], unit, effect, []);
        var left = new InvocationExpression(node, new MethodReferenceExpression(node, storage), [run], type, storage, [unit]);
        var right = CloneFragments.Ref(new LocalVariable("right", type));
        var select = CloneFragments.Ref(new LocalVariable("first", boolean));
        var selection = new SwitchExpression(node, select,
        [
            new SwitchArm(node, new ComparisonPattern(node, boolean, ComparisonKind.Equal, HandBuiltModel.Literal(boolean, true)), null, left),
            new SwitchArm(node, new CatchAllPattern(node, boolean, null), null, right),
        ], type);
        var call = CloneFragments.Call(tick, selection, 0);
        var writer = new CSharpWriter();

        using var signatures = StructReceivers.Enter(For(tick, ThisTier.Borrowed));
        BodyEmitter.ResetTemporaries();
        BodyEmitter.EmitSequenced(call, null, writer, new DiagnosticBag());

        var emitted = writer.ToString();
        Assert.Contains("scoped ref Gauge __e1 = ref global::System.Runtime.CompilerServices.Unsafe.NullRef<Gauge>();", emitted, StringComparison.Ordinal);
        Assert.Matches(@"(?s)case true:.*Effect\(\);\s+__e1 = ref .*Storage\(global::Standard.Void.Instance\);", emitted);
        Assert.Contains("__e1 = ref right;", emitted, StringComparison.Ordinal);
        Assert.Contains("global::GaugeExtensions.Tick(ref __e1);", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void AConditionalCallLendingItsReceiverIsRefusedRatherThanCalledOnTheOptional()
    {
        var built = new HandBuiltModel();
        var type = HandBuiltModel.OwnedStruct("Gauge");
        var block = new ExtensionBlock("self", "", new Scope(null), new ExtensionBlockDeclarationNode())
        {
            CarrierName = "GaugeExtensions",
            ResolvedReceiverType = type,
            Receiver = new LocalVariable("self", type) { IsReceiver = true },
        };
        var integer = built.Type("Int32");
        var bump = new Method("Bump", integer, [], default) { DeclaringBlock = block };
        var maybe = CloneFragments.Ref(new LocalVariable("maybe", new UnionType([type, built.Type("Void")])));
        var access = new MemberAccessExpression(HandBuiltModel.Node(), maybe, "Bump", integer, isConditional: true);
        var call = new InvocationExpression(HandBuiltModel.Node(), access, [], new UnionType([integer, built.Type("Void")]), bump, []);
        var diagnostics = new DiagnosticBag();
        using var signatures = StructReceivers.Enter(For(bump, ThisTier.Borrowed));

        _ = BodyEmitter.Render(call, diagnostics);

        Assert.Equal(BackendDiagnostics.EmissionFallback.Number, Assert.Single(diagnostics.ToImmutableArray()).Number);
    }

    [Fact]
    public void NestedReceiverSpellingRestoresTheOuterQualifier()
    {
        var outer = HandBuiltModel.OwnedStruct("Outer");
        var inner = HandBuiltModel.OwnedStruct("Inner");
        using var receiver = ReceiverSpelling.Enter(outer, qualifiesEveryMember: true);
        using(ReceiverSpelling.Enter(inner))
        {
            Assert.Equal("", ReceiverSpelling.Qualifier(outer, isStatic: false));
        }

        Assert.Equal("@this.", ReceiverSpelling.Qualifier(outer, isStatic: false));
    }

    private static Signatures For(Method method, ThisTier level)
    {
        return new Signatures(new Dictionary<object, MemberSignature> { [method] = MemberSignature.Nothing with { Level = level } },
            new Dictionary<object, MemberSignature>(), new Dictionary<object, MemberSignature>());
    }
}