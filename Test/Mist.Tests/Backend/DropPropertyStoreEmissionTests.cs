using System.Text.RegularExpressions;
using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class DropPropertyStoreEmissionTests
{
    private readonly LifetimeFragments f = new();

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, false, true)]
    [InlineData(false, true, false)]
    [InlineData(false, true, true)]
    [InlineData(true, false, false)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(true, true, true)]
    public void AStoreAfterAHandoffReleasesOnlyTheValueStillHeld(bool structOwner, bool structValue, bool conditional)
    {
        ConcreteType holder = structOwner ? f.RelevantStruct("PackedHolder") : f.Holder;
        MemberType present = structValue ? f.RelevantStruct("Packed") : f.Shared;
        var type = f.Optional(present);
        var property = AutoProperty("Kept", type, holder);
        var argument = read();
        Statement handoff = Run(f.Call(Take(type), argument));
        var store = new AssignmentExpression(HandBuiltModel.Node(), read(), Made(present), type);
        var second = new AssignmentExpression(HandBuiltModel.Node(), read(), new DefaultExpression(HandBuiltModel.Node(), type), type);
        var drop = new Method("Drop", f.Void, [], default)
        {
            DeclaringType = holder,
            Body = HandBuiltModel.Block(conditional ? f.If(HandBuiltModel.Block(handoff)) : handoff, Run(store), Run(second)),
        };
        _ = holder.MethodsList.RemoveAll(method => method.Name == "Drop");
        holder.MethodsList.Add(drop);
        f.AddSourceTypes(holder, present);
        var plan = new LifetimePlan(new FlowGraphs(), new Dictionary<LocalVariable, LocalDeclarationStatement>());
        plan.Cover(property);
        plan.Follow(property);
        plan.Owe(property);
        plan.Mark(argument, property, owned: false);
        plan.Mark(store, property, owned: true);
        plan.Mark(second, property, owned: true);
        using var lifetime = LifetimeLowering.Enter(plan);
        using var construction = ConstructionLowering.Enter();

        var body = new CSharpWriter();
        BodyEmitter.ResetTemporaries();
        MethodEmitter.Emit(drop, emitReadonly: false, body, new DiagnosticBag(), holder);
        var emitted = body.ToString();
        var storage = BackingStorage.DeclaredField(property);
        var writer = new CSharpWriter();
        PropertyEmitter.Emit(property, emitReadonly: false, readonlyGetter: false, writer, new DiagnosticBag());

        Assert.NotNull(storage);
        Assert.DoesNotContain("this.Kept =", emitted, StringComparison.Ordinal);
        Assert.DoesNotContain("this." + ConstructionLowering.PropertyStore(property) + " =", emitted, StringComparison.Ordinal);
        var handoffFlag = HandoffFlag(emitted);
        var stores = emitted.Split('\n').Where(line => line.Contains($"ref this.{storage}", StringComparison.Ordinal)).ToArray();
        Assert.Equal(2, stores.Length);
        Assert.All(stores, line =>
        {
            Assert.Contains(structValue ? $"if ({handoffFlag})" : $", ref {handoffFlag})", line);
            Assert.Contains($", ref {handoffFlag})", line);
        });
        Assert.Contains(structValue ? "MistConstruction.Assign(MistConstruction.Locate(ref " + storage : "MistExchange.Assign<", writer.ToString());

        Assert.Matches(@"finally\s*\{\s*if \(__e\d+\)", emitted);

        Expression read()
        {
            return Read(holder, property.Name, type, new PropertyResult(property, holder, []));
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void AStoreUsedAsAValueStillHonoursTheHandoff(bool structOwner, bool structValue)
    {
        ConcreteType holder = structOwner ? f.RelevantStruct("PackedHolder") : f.Holder;
        MemberType present = structValue ? f.RelevantStruct("Packed") : f.Shared;
        var type = f.Optional(present);
        var kept = AutoProperty("Kept", type, holder);
        var second = AutoProperty("Second", type, holder);
        var argument = Read(holder, kept.Name, type, new PropertyResult(kept, holder, []));
        var store = new AssignmentExpression(HandBuiltModel.Node(), Read(holder, kept.Name, type, new PropertyResult(kept, holder, [])), Made(present), type);
        var chained = new AssignmentExpression(HandBuiltModel.Node(), Read(holder, second.Name, type, new PropertyResult(second, holder, [])), store, type);

        var emitted = EmitDrop(holder, present, kept, argument, store, Run(f.Call(Take(type), argument)), Run(chained));

        var flag = HandoffFlag(emitted);
        Assert.DoesNotContain("this." + ConstructionLowering.PropertyStore(kept) + " =", emitted, StringComparison.Ordinal);
        Assert.DoesNotContain("this.Kept =", emitted, StringComparison.Ordinal);
        var written = Assert.Single(emitted.Split('\n'), line => line.Contains($"ref this.{BackingStorage.DeclaredField(kept)}", StringComparison.Ordinal));
        Assert.Contains(structValue ? $"if ({flag})" : $", ref {flag})", written, StringComparison.Ordinal);
    }

    [Fact]
    public void AStructFieldHandoffMarksItsFlagWhereTheReadCanReachIt()
    {
        var holder = f.RelevantStruct("PackedHolder");
        var packed = f.RelevantStruct("Packed");
        var type = f.Optional(packed);
        var field = new Field("Kept", type, OwnershipKind.Owned, default) { DeclaringType = holder };
        holder.FieldsList.Add(field);
        var argument = Read(holder, field.Name, type, new FieldResult(field, holder, []));
        f.AddSourceTypes(f.Sink);

        var emitted = EmitDrop(holder, packed, field, argument, store: null, Run(f.Call(Take(type), argument)));

        var read = Assert.Single(emitted.Split('\n'), line => line.Contains("MistConstruction.ReadField(", StringComparison.Ordinal));
        Assert.Contains($"ref {HandoffFlag(emitted)})", read, StringComparison.Ordinal);
        Assert.DoesNotMatch(@"static \(?__e\d+\)? =>", read);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void AnAsyncStructDropReleasesTheDisplacedPropertyValue(bool awaitedInput, bool handoff)
    {
        var holder = f.RelevantStruct("AsyncHolder");
        var present = f.RelevantStruct("Packed");
        var type = f.Optional(present);
        var property = AutoProperty("Kept", type, holder);
        var argument = read();
        var pending = f.Local("pending", f.TaskOf(present));
        Expression input = awaitedInput ? Drop(pending) : Made(present);
        var store = new AssignmentExpression(HandBuiltModel.Node(), read(), input, type);
        var drop = new Method("Drop", f.TaskOf(f.Void), [], new MemberModifiers { IsAsync = true })
        {
            DeclaringType = holder,
            Body = HandBuiltModel.Block(handoff ? Run(f.Call(Take(type), argument)) : Run(f.Call(f.Risky)), Run(store)),
        };
        _ = holder.MethodsList.RemoveAll(method => method.Name == "Drop");
        holder.MethodsList.Add(drop);
        f.AddSourceTypes(holder, present);
        var plan = new LifetimePlan(new FlowGraphs(), new Dictionary<LocalVariable, LocalDeclarationStatement>());
        plan.Cover(property);
        plan.Owe(property);
        plan.Mark(store, property, owned: true);
        if(handoff)
        {
            plan.Follow(property);
            plan.Mark(argument, property, owned: false);
        }

        using var lifetime = LifetimeLowering.Enter(plan);
        using var construction = ConstructionLowering.Enter();
        var writer = new CSharpWriter();
        BodyEmitter.ResetTemporaries();
        MethodEmitter.Emit(drop, emitReadonly: false, writer, new DiagnosticBag(), holder);
        var emitted = writer.ToString();
        var storage = BackingStorage.DeclaredField(property);
        var written = Assert.Single(emitted.Split('\n'), line => line.Contains($"ref this.{storage}", StringComparison.Ordinal));

        Assert.Contains(awaitedInput ? "MistExchange.TakeInto<" : "MistExchange.Assign<", written, StringComparison.Ordinal);
        Assert.Contains(".Drop();", written, StringComparison.Ordinal);
        Assert.DoesNotContain($"this.{storage} =", emitted, StringComparison.Ordinal);
        if(awaitedInput)
        {
            Assert.True(written.IndexOf("await pending", StringComparison.Ordinal) < written.IndexOf($"ref this.{storage}", StringComparison.Ordinal), written);
        }

        if(handoff)
        {
            Assert.Contains($", ref {HandoffFlag(emitted)})", written, StringComparison.Ordinal);
        }

        Expression read()
        {
            return Read(holder, property.Name, type, new PropertyResult(property, holder, []));
        }
    }

    private static Property AutoProperty(string name, IMistType type, ConcreteType holder)
    {
        var property = new Property(name, type, default)
        {
            DeclaringType = holder,
            Getter = new PropertyAccessor { IsAuto = true },
            Setter = new PropertyAccessor { IsAuto = true },
        };
        holder.PropertiesList.Add(property);
        return property;
    }

    private static MemberAccessExpression Read(ConcreteType holder, string name, IMistType type, LookupResult member)
    {
        return new MemberAccessExpression(HandBuiltModel.Node(), new ThisExpression(HandBuiltModel.Node(), holder), name, type, member: member);
    }

    private Method Take(IMistType type)
    {
        return new Method("Take", f.Void, [new Parameter("value", type)], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink, Body = HandBuiltModel.Block() };
    }

    private static string HandoffFlag(string emitted)
    {
        var flag = Regex.Match(emitted, @"Handed\([^\n]+ref (?<held>__e\d+)\)").Groups["held"].Value;
        Assert.NotEmpty(flag);
        return flag;
    }

    private string EmitDrop(
        ConcreteType holder, MemberType present, object slot, Expression handed, AssignmentExpression? store, params Statement[] statements)
    {
        var drop = new Method("Drop", f.Void, [], default) { DeclaringType = holder, Body = HandBuiltModel.Block(statements) };
        _ = holder.MethodsList.RemoveAll(method => method.Name == "Drop");
        holder.MethodsList.Add(drop);
        f.AddSourceTypes(holder, present);
        var plan = new LifetimePlan(new FlowGraphs(), new Dictionary<LocalVariable, LocalDeclarationStatement>());
        plan.Cover(slot);
        plan.Follow(slot);
        plan.Owe(slot);
        plan.Mark(handed, slot, owned: false);
        if(store is not null)
        {
            plan.Mark(store, slot, owned: true);
        }

        using var lifetime = LifetimeLowering.Enter(plan);
        using var construction = ConstructionLowering.Enter();
        var body = new CSharpWriter();
        BodyEmitter.ResetTemporaries();
        MethodEmitter.Emit(drop, emitReadonly: false, body, new DiagnosticBag(), holder);
        return body.ToString();
    }
}