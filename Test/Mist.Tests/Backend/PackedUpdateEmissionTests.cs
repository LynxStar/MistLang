using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class PackedUpdateEmissionTests
{
    private const string Runtime = @"[\w.]*PackedAccess";

    private readonly LifetimeFragments f = new();
    private readonly StructType number = new("Number", "Probe", null, null, null)
    {
        Modifiers = new MemberModifiers { Accessibility = Accessibility.Private },
        CloneSource = new StructType("Int32", "Standard", null, null, null) { Modifiers = new MemberModifiers { IsIntrinsic = true } },
    };
    private readonly StructType packet = HandBuiltModel.Struct("Packet");

    [Fact]
    public void AnAwaitedUpdateThroughAPrivateTypeStaysInTheEnclosingBody()
    {
        var pending = LifetimeFragments.Drop(f.Local("pending", f.ValueTaskOf(number)));

        var emitted = Emit(LifetimeFragments.Ref(new LocalVariable("value", packet)), pending, IncrementForm.None);

        Assert.Matches($@"^_ = \({Runtime}\.Get<Packet, Number>\(ref value, [^;]*\) switch {{ var (\w+) => {Runtime}\.Set<Packet, Number>\(ref value, [^;]*, \1 \+= await pending\) }}\);$", emitted);
    }

    [Fact]
    public void APostfixUpdateAnswersTheValueBeforeTheWrite()
    {
        var emitted = Emit(LifetimeFragments.Ref(new LocalVariable("value", packet)), HandBuiltModel.Literal(number, 1L), IncrementForm.Postfix);

        Assert.Matches(@"switch { var (\w+) => \(\1 switch { var (\w+) => .*Set<.*, \+\+\2\) }, \1\)\.Item2 }\);$", emitted);
    }

    [Fact]
    public void AnUpdateSelectsItsReceiverOnceAcrossAnAwait()
    {
        var holder = HandBuiltModel.Class("Holder");
        var held = new Field("Held", packet, default, default) { DeclaringType = holder };
        var next = new Method("Next", holder, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        var receiver = new MemberAccessExpression(HandBuiltModel.Node(), f.Call(next), held.Name, packet, member: new FieldResult(held, holder, []));
        var pending = LifetimeFragments.Drop(f.Local("pending", f.ValueTaskOf(number)));

        var emitted = Emit(receiver, pending, IncrementForm.None);

        Assert.Matches(@"^_ = \(Sink\.Next\(\) switch { var (\w+) => \(.*Get<.*\(ref \1\.Held, .*Set<.*\(ref \1\.Held, .*await pending", emitted);
        _ = Assert.Single(emitted.Split("Next()").Skip(1));
    }

    [Fact]
    public void AnUpdateOfAnOwnComponentNamesTheCarriedReceiver()
    {
        using var carried = ReceiverSpelling.Enter(packet, hasCell: true);

        var emitted = Emit(receiver: null, HandBuiltModel.Literal(number, 1L), IncrementForm.None);

        Assert.Contains($"(ref {ReceiverSpelling.This}, ", emitted, StringComparison.Ordinal);
        Assert.DoesNotContain("(ref this,", emitted, StringComparison.Ordinal);
    }

    private string Emit(Expression? receiver, Expression value, IncrementForm form)
    {
        var node = HandBuiltModel.Node();
        var inner = HandBuiltModel.Struct("Inner");
        var hidden = new StructType("Hidden", "Probe", inner.Scope, inner, null) { Modifiers = new MemberModifiers { Accessibility = Accessibility.Private } };
        var field = Declare(hidden, "Number", number);
        var part = Declare(inner, "Part", hidden);
        var held = Declare(packet, "Inner", inner);
        var region = new PackedRegion(node, true, null, null);
        packet.PackedRegions.Add(region);
        region.Entries.Add(new PackedEntry(held, 0, node));
        Expression root = receiver is null ? new FieldReferenceExpression(node, held)
            : new MemberAccessExpression(node, receiver, held.Name, inner, member: new FieldResult(held, packet, []));
        var middle = new MemberAccessExpression(node, root, part.Name, hidden, member: new FieldResult(part, inner, []));
        var target = new MemberAccessExpression(node, middle, field.Name, number, member: new FieldResult(field, hidden, []));
        var writer = new CSharpWriter();
        BodyEmitter.ResetTemporaries();

        BodyEmitter.EmitSequenced(new CompoundAssignmentExpression(node, target, BinaryOperatorKind.Add, value, number, null, form), null, writer, new DiagnosticBag());

        return writer.ToString().Trim();
    }

    private static Field Declare(StructType owner, string name, IMistType type)
    {
        var field = new Field(name, type, default, default) { DeclaringType = owner, DeclarationNode = HandBuiltModel.Node() };
        owner.FieldsList.Add(field);
        return field;
    }
}