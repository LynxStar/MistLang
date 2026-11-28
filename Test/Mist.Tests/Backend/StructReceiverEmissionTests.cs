using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using Mist.Tests.ProgramAnalysis;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.Backend;

/// <summary>
/// A struct receiver a member changes in place is passed as its location (ownership-v3 Requirement 7.2): an extension
/// member held at borrowed takes <c>this ref</c> and is called with <c>ref</c>, a value made to be a receiver is held in the
/// caller's temporary so the change stays on the value the caller releases, and a local function of a struct member that
/// reaches <c>this</c> takes the receiver as its first parameter.
/// </summary>
[Trait("Tier", "3")]
public sealed class StructReceiverEmissionTests
{
    private readonly OwnedSlotFragments f = new();
    private readonly StructType gauge;
    private readonly Field n;
    private readonly ExtensionBlock block;

    public StructReceiverEmissionTests()
    {
        gauge = new StructType("Gauge", "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>())
        {
            Modifiers = DeclarationFragments.Public with { IsOwned = true },
        };
        _ = Hold(gauge, "E", f.Engine);
        n = Hold(gauge, "N", f.Int32);
        block = new ExtensionBlock("self", "Probe", new Scope(null), new ExtensionBlockDeclarationNode())
        {
            CarrierName = "GaugeExtensions",
            ResolvedReceiverType = gauge,
            Receiver = new LocalVariable("self", gauge) { IsReceiver = true },
        };
    }

    [Fact]
    public void AnExtensionMemberThatChangesItsOwnedStructReceiverTakesItsLocation()
    {
        _ = Member("Tick", f.Void, Run(Assign(Access(Ref(block.Receiver!), n), HandBuiltModel.Literal(f.Int32, 1L))));
        _ = Member("Look", f.Int32, new ReturnStatement(Access(Ref(block.Receiver!), n), f.Int32));

        var lines = Emit().Split('\n').Select(line => line.Trim()).ToList();

        Assert.Contains(lines, line => line.StartsWith("public static void Tick(this ref ", StringComparison.Ordinal));
        Assert.Contains(lines, line => line.StartsWith("public static int Look(this ", StringComparison.Ordinal) && !line.Contains("ref", StringComparison.Ordinal));
    }

    [Fact]
    public void ACallOfSuchAMemberPassesTheReceiversLocation()
    {
        var tick = Member("Tick", f.Void, Run(Assign(Access(Ref(block.Receiver!), n), HandBuiltModel.Literal(f.Int32, 1L))));
        var g = Local("g", gauge);

        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        BodyEmitter.EmitExpression(CallOn(Ref(g), tick), writer, diagnostics);

        Assert.EndsWith("GaugeExtensions.Tick(ref g)", writer.ToString(), StringComparison.Ordinal);
        Assert.Empty(diagnostics.ToImmutableArray());
    }

    [Fact]
    public void AValueMadeToBeAReceiverIsHeldInTheCallersTemporary()
    {
        var ticket = (StructType)LendingConventionTests.Type("linear struct");
        var punch = new Method("Punch", f.Void, [], DeclarationFragments.Public) { DeclaringType = ticket, DeclaredThisTier = ThisTier.Borrowed };
        ticket.MethodsList.Add(punch);
        ticket.MethodsList.Add(new Method("Drop", f.Void, [], DeclarationFragments.Public) { DeclaringType = ticket, Body = HandBuiltModel.Block() });
        var program = Class("Program", default);
        var body = HandBuiltModel.Block(Run(CallOn(New(ticket), punch)));
        var main = new Method("Main", f.Void, [], DeclarationFragments.Public with { IsStatic = true }) { DeclaringType = program, Body = body };

        var text = EmitBody(main, body, program);

        Assert.Contains("MistOwnership.Lent(ref __", text, StringComparison.Ordinal);
        Assert.Contains(".Punch();", text, StringComparison.Ordinal);
    }

    [Fact]
    public void ACopyableOwnedStructReceiverThatIsChangedIsTheCallersLocationAndAFreshOneATemporary()
    {
        var pos = new StructType("Pos", "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>())
        {
            Modifiers = DeclarationFragments.Public with { IsOwned = true },
        };
        var x = Hold(pos, "X", f.Int32);
        var copyable = new ExtensionBlock("self", "Probe", new Scope(null), new ExtensionBlockDeclarationNode())
        {
            CarrierName = "PosExtensions",
            ResolvedReceiverType = pos,
            Receiver = new LocalVariable("self", pos) { IsReceiver = true },
        };
        var grow = new Method("Grow", f.Void, [], DeclarationFragments.Public)
        {
            DeclaringBlock = copyable,
            Body = HandBuiltModel.Block(Run(Assign(Access(Ref(copyable.Receiver!), x), HandBuiltModel.Literal(f.Int32, 1L)))),
        };
        copyable.MethodsList.Add(grow);

        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        BodyEmitter.ResetTemporaries();
        BodyEmitter.EmitExpression(CallOn(New(pos), grow), writer, diagnostics);

        Assert.Contains("PosExtensions.Grow(ref MistOwnership.Lent(ref (new ", writer.ToString(), StringComparison.Ordinal);
        Assert.Empty(diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData(true, "ref")]
    [InlineData(false, "in")]
    public void ALocalFunctionOfAStructMemberThatReachesThisTakesTheReceiver(bool writes, string passing)
    {
        Statement reached = writes ? Run(Assign(Access(This(gauge), n), HandBuiltModel.Literal(f.Int32, 1L))) : new ReturnStatement(Access(This(gauge), n), f.Int32);
        var step = new Method("Step", writes ? f.Void : f.Int32, [], default) { Body = HandBuiltModel.Block(reached) };
        var body = HandBuiltModel.Block(new LocalFunctionStatement(step, []), Run(Call(step)));
        var tick = new Method("Tick", f.Void, [], DeclarationFragments.Public) { DeclaringType = gauge, Body = body };
        gauge.MethodsList.Add(tick);

        var text = EmitBody(tick, body, gauge);

        Assert.Contains($"Step({passing} ", text, StringComparison.Ordinal);
        Assert.Contains("@this.N", text, StringComparison.Ordinal);
        Assert.Contains($"Step({passing} this);", text, StringComparison.Ordinal);
    }

    private Method Member(string name, IMistType returns, params Statement[] statements)
    {
        var method = new Method(name, returns, [], DeclarationFragments.Public) { DeclaringBlock = block, Body = HandBuiltModel.Block(statements) };
        block.MethodsList.Add(method);
        return method;
    }

    private string Emit()
    {
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        var anyEmitted = false;

        BodyEmitter.ResetTemporaries();
        ExtensionBlockEmitter.Emit(block, writer, diagnostics, ref anyEmitted);

        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString().ReplaceLineEndings("\n");
    }

    private static string EmitBody(Method method, Block body, MemberType owner)
    {
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        BodyEmitter.ResetTemporaries();
        BodyEmitter.EmitMethodBody(method, body, writer, diagnostics, owner: owner);

        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString().ReplaceLineEndings("\n");
    }
}