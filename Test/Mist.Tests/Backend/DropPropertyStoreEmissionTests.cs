using System.Text.RegularExpressions;
using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model;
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
        var property = new Property("Kept", type, default)
        {
            DeclaringType = holder,
            Getter = new PropertyAccessor { IsAuto = true },
            Setter = new PropertyAccessor { IsAuto = true },
        };
        holder.PropertiesList.Add(property);
        var take = new Method("Take", f.Void, [new Parameter("value", type)], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        var argument = read();
        Statement handoff = Run(f.Call(take, argument));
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
        var plan = new LifetimePlan(new Dictionary<LocalVariable, LocalDeclarationStatement>());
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
        var handoffFlag = Regex.Match(emitted, @"Handed\([^\n]+ref (?<held>__e\d+)\)").Groups["held"].Value;
        Assert.NotEmpty(handoffFlag);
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
            return new MemberAccessExpression(HandBuiltModel.Node(), new ThisExpression(HandBuiltModel.Node(), holder), property.Name, type,
                member: new PropertyResult(property, holder, []));
        }
    }
}