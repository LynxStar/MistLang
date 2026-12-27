using System.Text.RegularExpressions;
using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Backend;

public sealed class ReplacementLifetimeEmissionTests
{
    private readonly LifetimeFragments f = new();

    [Fact]
    [Trait("Tier", "2")]
    public void ARelevantReferenceAutoSetterReleasesOnlyPresentBackingStorage()
    {
        var property = new Property("Slot", f.Shared, default)
        {
            DeclaringType = f.Box,
            Getter = new PropertyAccessor { IsAuto = true },
            Setter = new PropertyAccessor { IsAuto = true },
        };
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        PropertyEmitter.Emit(property, emitReadonly: false, readonlyGetter: false, writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Matches(@"MistExchange\.Assign<Shared>\(ref field, value, static (__e\d+) => \{ if \(\1 is not null\) \{ \1\.Drop\(\);", writer.ToString());
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AnAbstractRelevantPropertyKeepsItsBodilessSetter()
    {
        var property = new Property("Slot", f.Shared, default)
        {
            DeclaringType = new AbstractType("Contract", "Probe", new Scope(null), null, null),
            Getter = new PropertyAccessor { IsAuto = true },
            Setter = new PropertyAccessor { IsAuto = true },
        };
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        PropertyEmitter.Emit(property, emitReadonly: false, readonlyGetter: false, writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Contains("Shared Slot { get; set; }", writer.ToString());
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false)]
    [InlineData(true)]
    public void AConstructorReleasesTheReferenceItsGetOnlyPropertyDisplaces(bool qualified)
    {
        var holder = HandBuiltModel.Class("Owner");
        var property = new Property("Slot", f.Shared, default) { DeclaringType = holder, Getter = new PropertyAccessor { IsAuto = true } };
        holder.PropertiesList.Add(property);
        var node = HandBuiltModel.Node();
        Expression target = qualified
            ? new MemberAccessExpression(node, new ThisExpression(node, holder), property.Name, f.Shared, member: new PropertyResult(property, holder, []))
            : new PropertyReferenceExpression(node, property);
        var constructor = new Constructor(holder.Name, holder, [], default)
        {
            DeclaringType = holder,
            Body = HandBuiltModel.Block(Run(new AssignmentExpression(node, target, f.New(2, f.Shared), f.Shared))),
        };
        holder.ConstructorsList.Add(constructor);
        var writer = new CSharpWriter();

        PropertyEmitter.Emit(property, emitReadonly: false, readonlyGetter: false, writer, new DiagnosticBag());

        Assert.Matches(@"MistExchange\.Assign<Shared>\(ref (this\.)?__fieldλSlot, new Shared\(2\), static (__e\d+) => \{ if \(\2 is not null\) \{ \2\.Drop\(\);",
            EmittedMethod(constructor, holder));
        Assert.Contains("private Shared __fieldλSlot;", writer.ToString());
        Assert.Contains("get => __fieldλSlot;", writer.ToString());
        Assert.DoesNotContain("set", writer.ToString());
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(false)]
    [InlineData(true)]
    public void StorageAConstructorReplacesHasANameNoMistIdentifierCanSpell(bool isStatic)
    {
        var property = new Property("Slot", f.Shared, new MemberModifiers { IsStatic = isStatic })
        {
            DeclaringType = f.Box,
            Getter = new PropertyAccessor { IsAuto = true },
        };

        var storage = BackingStorage.DeclaredField(property);

        Assert.NotNull(storage);
        Assert.Contains(storage, letter => !char.IsAscii(letter));
        Assert.Equal(storage, BackingStorage.Slot(property));
        Assert.Equal(storage, BackingStorage.MetadataName(property));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AConstructorStoreIsNotCapturedByALocalSpelledLikeDeclaredStorage()
    {
        var holder = HandBuiltModel.Class("Owner");
        var property = new Property("Slot", f.Shared, default) { DeclaringType = holder, Getter = new PropertyAccessor { IsAuto = true } };
        holder.PropertiesList.Add(property);
        var node = HandBuiltModel.Node();
        var local = f.Local("__Slot_field", f.Shared);
        var constructor = new Constructor(holder.Name, holder, [], default)
        {
            DeclaringType = holder,
            Body = HandBuiltModel.Block(
                Declare(local, f.New(9, f.Shared)),
                Run(new AssignmentExpression(node, new PropertyReferenceExpression(node, property), f.New(2, f.Shared), f.Shared))),
        };
        holder.ConstructorsList.Add(constructor);

        var emitted = EmittedMethod(constructor, holder);

        Assert.Contains("__Slot_field = new Shared(9);", emitted);
        Assert.DoesNotContain("ref __Slot_field", emitted);
        Assert.Contains($"ref {BackingStorage.Slot(property)}, new Shared(2)", emitted);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AUserSetterDoesNotAcquireAnImplicitReleaseFromAnAutoGetter()
    {
        var property = new Property("Slot", f.Shared, default)
        {
            DeclaringType = f.Box,
            Getter = new PropertyAccessor { IsAuto = true },
            Setter = new PropertyAccessor { Body = HandBuiltModel.Block(Run(f.Call(f.Risky))) },
        };
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        PropertyEmitter.Emit(property, emitReadonly: false, readonlyGetter: false, writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Contains("Risky()", writer.ToString());
        Assert.DoesNotContain(".Drop()", writer.ToString());
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AnInheritedDropFollowsALocalFirstAssignedOnOnePath()
    {
        var type = f.Inheriting(isStruct: true);
        var local = f.Local("slot", type);

        var emitted = Emitted(HandBuiltModel.Block(
            Declare(local, null), f.If(HandBuiltModel.Block(Run(Assign(local, Made(type))))), Run(Assign(local, Made(type)))));

        var held = Assert.Single(Regex.Matches(emitted, @"Derived slot = default!;\s*var (?<held>__e\d+) = false;")).Groups["held"].Value;
        Assert.Equal(2, Regex.Matches(emitted, @"\.Drop\(\);").Count);
        Assert.Matches($@"finally\s*\{{\s*if \({held}\)\s*\{{\s*slot\.Drop\(\);", emitted);
        Assert.Matches($@"MistExchange\.Assign<Derived>\(ref slot, new Derived\(\), .*\.Drop\(\); \}}, ref {held}\)", emitted);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false)]
    [InlineData(true)]
    public void AReplacementOfALiveLocalUsesItsGuardAndAReleaseCallback(bool take)
    {
        var a = f.Local("a", f.Optional(f.Token), OwnershipKind.Owned);
        var b = f.Local("b", a.Type, OwnershipKind.Owned);
        Expression value = take ? new ReplaceExpression(HandBuiltModel.Node(), Ref(b),
            new VoidLiteralExpression(HandBuiltModel.Node(), VoidReading.Absence, b.Type), b.Type, isTake: true) : f.New(2);
        var declaration = Declare(a, f.New(1));
        var source = Declare(b, f.New(3));
        var assignment = Assign(a, value);
        var plan = new LifetimePlan(new FlowGraphs(), new Dictionary<LocalVariable, LocalDeclarationStatement> { [a] = declaration, [b] = source });
        plan.Cover(a);
        plan.Replace(assignment, a, Holding.Owned | Holding.Unowned);
        plan.Mark(assignment, a, owned: true);

        using var active = LifetimeLowering.Enter(plan);
        var emitted = Emitted(HandBuiltModel.Block(declaration, source, Run(assignment)));

        Assert.Contains(take ? "MistExchange.TakeInto<Token?>(MistExchange.Replace<Token?>(null, ref b), ref a, static"
            : "MistExchange.Assign<Token?>(ref a, new Token(2), static", emitted, StringComparison.Ordinal);
        Assert.Contains("?.Drop(); }", emitted, StringComparison.Ordinal);
        Assert.Contains("}, ref __e1)", emitted, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void TheGuardIsClearedBeforeReleasingAndResetAfterTheStore()
    {
        var writer = new CSharpWriter();
        ExchangeLowering.Emit(writer);
        var emitted = writer.ToString();
        var guarded = emitted[emitted.IndexOf("End<T> end, ref bool held", StringComparison.Ordinal)..];
        var clear = guarded.IndexOf("held = false;", StringComparison.Ordinal);
        var release = guarded.IndexOf("end(slot);", StringComparison.Ordinal);
        var store = guarded.IndexOf("slot = value;", StringComparison.Ordinal);
        var reset = guarded.IndexOf("held = true;", StringComparison.Ordinal);

        Assert.True(clear >= 0 && clear < release && release < store && store < reset, emitted);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AFieldReplacementUsesTheSameReleaseCallbackWithoutALocalGuard()
    {
        var assignment = new AssignmentExpression(HandBuiltModel.Node(), new FieldReferenceExpression(HandBuiltModel.Node(), f.First), f.New(2), f.Token);
        var plan = new LifetimePlan(new FlowGraphs(), new Dictionary<LocalVariable, LocalDeclarationStatement>());
        plan.Replace(assignment, null, Holding.Owned);

        using var active = LifetimeLowering.Enter(plan);
        var emitted = Emitted(HandBuiltModel.Block(Run(assignment)));

        Assert.Contains("MistExchange.Assign<Token>(ref ", emitted, StringComparison.Ordinal);
        Assert.Contains("First, new Token(2), static", emitted, StringComparison.Ordinal);
        Assert.Contains("static __e1 => { if (__e1 is not null) { __e1.Drop(); } });", emitted, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AStaticRelevantFieldReleasesOnlyAPresentDisplacedValue()
    {
        var slot = new Field("Slot", f.Shared, OwnershipKind.Unrestricted, new MemberModifiers { IsStatic = true }) { DeclaringType = f.Box };
        var assignment = Store(slot, f.New(2, f.Shared));
        var plan = new LifetimePlan(new FlowGraphs(), new Dictionary<LocalVariable, LocalDeclarationStatement>());
        plan.Replace(assignment, null, Holding.Owned);

        using var active = LifetimeLowering.Enter(plan);
        var emitted = Emitted(HandBuiltModel.Block(Run(assignment)));

        Assert.Contains("MistExchange.Assign<Shared>(ref Box.Slot, new Shared(2), static __e1 => { if (__e1 is not null) { __e1.Drop(); } });", emitted, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AStaticRelevantStructReleasesTheDisplacedValueThroughTheAssignmentCallback()
    {
        var type = HandBuiltModel.Struct("Counted");
        type.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant };
        type.MethodsList.Add(new Method("Drop", f.Void, [], default) { DeclaringType = type });
        var slot = new Field("Slot", type, OwnershipKind.Unrestricted, new MemberModifiers { IsStatic = true }) { DeclaringType = f.Box };
        var assignment = Store(slot, Ref(f.Local("next", type)));
        var plan = new LifetimePlan(new FlowGraphs(), new Dictionary<LocalVariable, LocalDeclarationStatement>());
        plan.Replace(assignment, null, Holding.Owned);

        using var active = LifetimeLowering.Enter(plan);
        var emitted = Emitted(HandBuiltModel.Block(Run(assignment)));

        Assert.Contains("MistConstruction.Assign(MistConstruction.Locate(ref Box.Slot, ref Box.", emitted, StringComparison.Ordinal);
        Assert.Contains("MistConstruction.Read<Counted>(next, true), static (__e1, _) => { __e1.Drop(); }).Value;", emitted, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ADiscardedStaticReplaceEndsTheValueWithItsOwnConstructionState()
    {
        var type = HandBuiltModel.Struct("Counted");
        type.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant };
        type.MethodsList.Add(new Method("Drop", f.Void, [], default) { DeclaringType = type });
        var slot = new Field("Slot", type, OwnershipKind.Unrestricted, new MemberModifiers { IsStatic = true }) { DeclaringType = f.Box };
        var place = new FieldReferenceExpression(HandBuiltModel.Node(), slot);
        var replace = new ReplaceExpression(HandBuiltModel.Node(), place, Ref(f.Local("next", type)), type);
        var plan = new LifetimePlan(new FlowGraphs(), new Dictionary<LocalVariable, LocalDeclarationStatement>());
        plan.EndAtStatement(replace);

        using var active = LifetimeLowering.Enter(plan);
        var emitted = Emitted(HandBuiltModel.Block(Run(replace)));

        Assert.Contains("MistConstruction.Release(MistConstruction.Replace(MistConstruction.Read<Counted>(next, true), MistConstruction.Locate(ref Box.Slot,", emitted, StringComparison.Ordinal);
        Assert.Contains("static (__e1, _) => { __e1.Drop(); });", emitted, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ARefStructFieldReplacementRetainsTheUnconditionalRelease()
    {
        var slot = new Field("Slot", f.Lease, OwnershipKind.Unrestricted, default) { DeclaringType = f.Holder };
        var assignment = Store(slot, Ref(f.Local("next", f.Lease)));
        var plan = new LifetimePlan(new FlowGraphs(), new Dictionary<LocalVariable, LocalDeclarationStatement>());
        plan.Replace(assignment, null, Holding.Owned);

        using var active = LifetimeLowering.Enter(plan);
        var emitted = Emitted(HandBuiltModel.Block(Run(assignment)));

        Assert.Contains("MistExchange.Assign<Lease>(ref this.Slot, next, static __e1 => { __e1.Drop(); });", emitted, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AConditionalFieldReplacementEvaluatesTheValueOnlyForAPresentReceiver()
    {
        var receiver = f.Local("holder", f.Optional(f.Holder));
        var slot = new MemberAccessExpression(HandBuiltModel.Node(), Ref(receiver), f.First.Name, f.Optional(f.Token),
            isConditional: true, member: new FieldResult(f.First, f.Holder, []))
        { BoundReceiverType = f.Holder };
        var assignment = new AssignmentExpression(HandBuiltModel.Node(), slot, f.New(2), slot.Type);
        var plan = new LifetimePlan(new FlowGraphs(), new Dictionary<LocalVariable, LocalDeclarationStatement>());
        plan.Replace(assignment, null, Holding.Owned);

        using var active = LifetimeLowering.Enter(plan);
        var emitted = Emitted(HandBuiltModel.Block(Run(assignment)));

        Assert.Contains("MistExchange.Conditional<Token?>(holder is { } __e1 ? MistExchange.Assign<Token>(ref __e1.First, new Token(2), static", emitted, StringComparison.Ordinal);
        Assert.Contains("static __e2 => { if (__e2 is not null) { __e2.Drop(); } }) : default!)", emitted, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ATemporarySwitchWithNoOwnerReleasesItsCarrierAtTheEndOfTheSwitch()
    {
        var source = f.New(1);
        var arm = new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), source.Type, null), null, HandBuiltModel.Literal(f.Int32, 0));
        var choice = new SwitchExpression(HandBuiltModel.Node(), source, [arm], f.Int32);
        var plan = new LifetimePlan(new FlowGraphs(), new Dictionary<LocalVariable, LocalDeclarationStatement>());
        plan.HoldSwitch(choice);

        using var active = LifetimeLowering.Enter(plan);
        var emitted = Emitted(HandBuiltModel.Block(Return(choice)));

        Assert.Contains("finally", emitted, StringComparison.Ordinal);
        _ = Assert.Single(emitted.Split('\n'), line => line.Contains(".Drop();", StringComparison.Ordinal));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false)]
    [InlineData(true)]
    public void ATemporaryPatternProtectsBothTheUnmatchedCarrierAndTheMatchedBinding(bool switched)
    {
        var source = f.New(1);
        var binding = f.Local("bound");
        var pattern = new TypeTestPattern(HandBuiltModel.Node(), f.Token, binding);
        var test = new IsPatternExpression(HandBuiltModel.Node(), source, pattern, f.Boolean);
        var branch = new IfStatement(test, HandBuiltModel.Block(Run(f.Call(f.Risky))), null);
        var arm = new SwitchArm(HandBuiltModel.Node(), pattern, null, f.Call(f.Risky));
        var root = switched ? HandBuiltModel.Block(Return(new SwitchExpression(HandBuiltModel.Node(), source, [arm], f.Int32))) : HandBuiltModel.Block(branch);
        var site = new MovingPatternSite(pattern, binding, source, switched ? arm : test, switched ? arm : branch);
        var plan = new LifetimePlan(new FlowGraphs(), new Dictionary<LocalVariable, LocalDeclarationStatement>());
        plan.Cover(binding);
        plan.Owe(binding);
        plan.Bind(new PatternHandoff(site, source, Temporary: true));

        using var active = LifetimeLowering.Enter(plan);
        var emitted = Emitted(root);

        Assert.Contains("= false", emitted, StringComparison.Ordinal);
        Assert.Contains("bound.Drop();", emitted, StringComparison.Ordinal);
        Assert.Equal(2, emitted.Split(".Drop();", StringSplitOptions.None).Length - 1);
        Assert.Contains("finally", emitted, StringComparison.Ordinal);
    }
}