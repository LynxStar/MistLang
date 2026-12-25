using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class PackedExchangeEmissionTests
{
    private readonly HandBuiltModel model = new();
    private readonly StructType packet = HandBuiltModel.Struct("Packet");
    private readonly StructType number = new("Int32", "Standard", null, null, null)
    {
        Modifiers = new MemberModifiers { IsIntrinsic = true },
    };

    [Fact]
    public void APrivateComponentRequestsTheTypedSlotBridge()
    {
        var hidden = new StructType("Hidden", "Probe", packet.Scope, packet, null)
        {
            Modifiers = new MemberModifiers { Accessibility = Accessibility.Private },
        };
        var slot = Own("Part", hidden, throughThis: true);

        var text = Emit(new ReplaceExpression(HandBuiltModel.Node(), slot, Call("Value", hidden), hidden));

        Assert.Contains(PackedEmitter.AccessSlotName(["Part"]) + "Of<" + TypeNameEmitter.Emit(hidden) + ">()", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ASwapPassesTheContainingLocationsInLeftToRightOrder(bool nested)
    {
        var left = Component("Left", nested);
        var right = Component("Right", nested);

        var text = Emit(new SwapExpression(HandBuiltModel.Node(), left, right, model.Type("Void")));

        Assert.Equal(1, text.Split("Left()").Length - 1);
        Assert.Equal(1, text.Split("Right()").Length - 1);
        Assert.True(text.IndexOf("Left()", StringComparison.Ordinal) < text.IndexOf("Right()", StringComparison.Ordinal));
        Assert.Contains(".Swap<Packet, Packet, int>(ref Left(),", text, StringComparison.Ordinal);
        Assert.Contains("ref Right(),", text, StringComparison.Ordinal);
        Assert.Contains(PackedEmitter.AccessSlotName(nested ? ["Part", "Number"] : ["Part"]), text, StringComparison.Ordinal);
        Assert.DoesNotContain("MistExchange.Swap", text, StringComparison.Ordinal);
    }

    [Fact]
    public void AReplaceEvaluatesItsValueBeforeSelectingTheSlotAndYieldsTheOldValue()
    {
        var text = Emit(new ReplaceExpression(HandBuiltModel.Node(), Component("Slot", nested: true), Call("Value", number), number));

        Assert.Equal(1, text.Split("Slot()").Length - 1);
        Assert.Equal(1, text.Split("Value()").Length - 1);
        Assert.True(text.IndexOf("Value()", StringComparison.Ordinal) < text.IndexOf("Slot()", StringComparison.Ordinal));
        Assert.Contains(".Replace<Packet, int>(Value(), ref Slot(),", text, StringComparison.Ordinal);
        Assert.DoesNotContain("=> {", text, StringComparison.Ordinal);
    }

    [Fact]
    public void AMixedSwapKeepsTheOrdinaryOperandAsALocation()
    {
        var other = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("other", number));

        var text = Emit(new SwapExpression(HandBuiltModel.Node(), other, Component("Slot", nested: false), model.Type("Void")));

        Assert.Contains(".Swap<int, Packet, int>(ref other, null, ref Slot(),", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ADiscardedExchangeHasAValidStatementForm(bool swap)
    {
        var slot = Component("Slot", nested: false);
        Expression exchange = swap ? new SwapExpression(HandBuiltModel.Node(), slot, Component("Other", nested: false), model.Type("Void"))
            : new ReplaceExpression(HandBuiltModel.Node(), slot, HandBuiltModel.Literal(number, 1L), number);
        var writer = new CSharpWriter();

        BodyEmitter.EmitStatement(new ProgramModel.Model.Statements.ExpressionStatement(exchange), writer, new DiagnosticBag());

        Assert.DoesNotContain("_ = ", writer.ToString(), StringComparison.Ordinal);
        Assert.Null(DiscardedResult.Lead(exchange));
    }

    [Fact]
    public void ATakeOfARefinementUsesItsProvenStorageDefault()
    {
        var refined = new RefinedType(number, HandBuiltModel.Node());
        var field = new Field("Small", refined, default, default) { DeclaringType = packet };
        packet.FieldsList.Add(field);
        var region = new PackedRegion(HandBuiltModel.Node(), true, null, null);
        packet.PackedRegions.Add(region);
        region.Entries.Add(new PackedEntry(field, 0, HandBuiltModel.Node()));
        var slot = new FieldReferenceExpression(HandBuiltModel.Node(), field) { ImplicitReceiver = packet };
        var diagnostics = new DiagnosticBag();
        var expression = new ReplaceExpression(HandBuiltModel.Node(), slot, new DefaultExpression(HandBuiltModel.Node(), refined), refined, isTake: true);

        var text = BodyEmitter.Render(expression, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Contains("default(int)", text, StringComparison.Ordinal);
        Assert.Contains(".Replace<Packet, int>", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnOwnComponentOfAGenericStructNamesTheClosingBeingWritten(bool throughThis)
    {
        var parameter = DeclarationFragments.Parameter(packet, new Scope(null), "T");
        var closing = new ConstructedType(packet, [number]);
        using var written = UnionSpecialization.For(closing);
        using var substitution = TypeNameEmitter.Substituting(TypeSubstitution.ForReceiver(closing));

        var text = Emit(new ReplaceExpression(HandBuiltModel.Node(), Own("Part", parameter, throughThis), Call("Value", parameter), parameter));

        Assert.Contains(".Replace<Probe.Packet<int>, int>(Value(), ref this,", text, StringComparison.Ordinal);
    }

    [Fact]
    public void ARefStructPassesItsRegionBecauseItCannotBeBoxed()
    {
        var confined = new StructType("Packet", "", packet.Scope, null, null) { Modifiers = new MemberModifiers { IsRef = true } };
        var component = Component("Slot", nested: true, confined);

        var text = Emit(new ReplaceExpression(HandBuiltModel.Node(), component, Call("Value", number), number));

        Assert.Contains($".Replace<byte, int>(Value(), ref (Slot()).{PackedEmitter.RegionName("Part")}, Packet.{PackedEmitter.AccessSlotName(["Part", "Number"])}", text, StringComparison.Ordinal);
        Assert.DoesNotContain("new string", text, StringComparison.Ordinal);
    }

    private Expression Own(string name, ProgramModel.Contracts.Types.IMistType type, bool throughThis)
    {
        var field = new Field(name, type, default, default) { DeclaringType = packet };
        var region = new PackedRegion(HandBuiltModel.Node(), true, null, null);
        packet.PackedRegions.Add(region);
        region.Entries.Add(new PackedEntry(field, 0, HandBuiltModel.Node()));
        return throughThis
            ? new MemberAccessExpression(HandBuiltModel.Node(), new ThisExpression(HandBuiltModel.Node(), packet), name, type, member: new FieldResult(field, packet, []))
            : new FieldReferenceExpression(HandBuiltModel.Node(), field) { ImplicitReceiver = packet };
    }

    private Expression Component(string name, bool nested, StructType? owner = null)
    {
        var packet = owner ?? this.packet;
        var inner = HandBuiltModel.Struct("Inner");
        var field = new Field("Part", nested ? inner : number, default, default) { DeclaringType = packet };
        packet.FieldsList.Add(field);
        var region = new PackedRegion(HandBuiltModel.Node(), true, null, null);
        packet.PackedRegions.Add(region);
        region.Entries.Add(new PackedEntry(field, 0, HandBuiltModel.Node()));
        var root = new MemberAccessExpression(HandBuiltModel.Node(), Call(name, packet), field.Name, field.Type, member: new FieldResult(field, packet, []));
        if(!nested)
        {
            return root;
        }

        var leaf = new Field("Number", number, default, default) { DeclaringType = inner };
        inner.FieldsList.Add(leaf);
        return new MemberAccessExpression(HandBuiltModel.Node(), root, leaf.Name, number, member: new FieldResult(leaf, inner, []));
    }

    private static InvocationExpression Call(string name, ProgramModel.Contracts.Types.IMistType type)
    {
        var method = new Method(name, type, [], new MemberModifiers { IsStatic = true, IsRef = true });
        return new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), method), [], type, method, []);
    }

    private static string Emit(Expression expression)
    {
        BodyEmitter.ResetTemporaries();
        return BodyEmitter.Render(expression, new DiagnosticBag());
    }
}