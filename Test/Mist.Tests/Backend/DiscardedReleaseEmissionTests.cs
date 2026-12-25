using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class DiscardedReleaseEmissionTests
{
    private readonly LifetimeFragments f = new();

    [Theory]
    [InlineData("class", "local")]
    [InlineData("class", "field")]
    [InlineData("struct", "local")]
    [InlineData("struct", "field")]
    [InlineData("relevant", "element")]
    public void APlanMarkedReplaceReleasesTheReturnedValueOnce(string shape, string slot)
    {
        var relevant = shape == "relevant";
        var type = f.DisciplinedValue(relevant ? "class" : shape, relevant ? SubstructuralDiscipline.Relevant : SubstructuralDiscipline.Linear);
        var field = new Field("slot", type, OwnershipKind.Owned, default) { DeclaringType = f.Sink };
        var array = new ConstructedType(f.Model.Type("Array<,>"), [type]);
        Expression target = slot switch
        {
            "field" => new FieldReferenceExpression(HandBuiltModel.Node(), field),
            "element" => new IndexExpression(HandBuiltModel.Node(), Ref(f.Local("slots", array)), HandBuiltModel.Literal(f.Int32, 0), type),
            _ => Ref(f.Local("slot", type)),
        };
        var replace = new ReplaceExpression(HandBuiltModel.Node(), target, Fresh(type), type);
        var statement = Run(replace);
        var plan = new LifetimePlan(new Dictionary<LocalVariable, LocalDeclarationStatement>());
        plan.EndAtStatement(replace);
        using var active = LifetimeLowering.Enter(plan);
        LifetimeLowering.Reset();

        var emitted = Emitted(HandBuiltModel.Block(statement));

        Assert.True(LifetimeLowering.Used());

        Assert.StartsWith("MistOwnership.Ended(", emitted);
        Assert.Contains(".Replace", emitted, StringComparison.Ordinal);
        var storage = slot switch
        {
            "field" => "this.slot",
            "element" => "slots[0]",
            _ => "slot",
        };
        Assert.Contains($"ref {storage}", emitted);
        Assert.EndsWith(".Drop(); });", emitted);
        Assert.Equal(2, emitted.Split(".Drop()", StringSplitOptions.None).Length);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AReplaceAfterAHandoffRaisesTheFieldsFlagBeforeEndingTheOldValue(bool isStruct)
    {
        IMistType type = isStruct ? f.RelevantStruct("Packed") : f.Shared;
        var kept = new Field("Kept", type, default, default) { DeclaringType = f.Holder };
        f.Holder.FieldsList.Add(kept);
        var take = new Method("Take", f.Void, [new Parameter("value", type)], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        Expression fresh = isStruct ? Made((StructType)type) : f.New(7, f.Shared);
        var replace = new ReplaceExpression(HandBuiltModel.Node(), Ref(kept), fresh, type);
        var drop = f.HolderDrop(HandBuiltModel.Block(Run(f.Call(take, Ref(kept))), Run(replace)));

        var emitted = EmittedMethod(drop, f.Holder);

        var store = emitted.Split('\n').Single(line => line.Contains(".Replace", StringComparison.Ordinal));
        Assert.Contains("(MistOwnership.Taken(", store, StringComparison.Ordinal);
        Assert.Matches(@"ref __e\d+\), static ", store);
    }

    [Theory]
    [InlineData("class", false)]
    [InlineData("class", true)]
    [InlineData("property", false)]
    [InlineData("property", true)]
    [InlineData("struct", false)]
    [InlineData("struct", true)]
    public void ACoalescingStoreRaisesTheSlotsFlagOnlyWhereItStores(string shape, bool conditional)
    {
        var present = shape == "struct" ? f.RelevantStruct("Packed") : (MemberType)f.Shared;
        var type = f.Optional(present);
        var kept = new Field("Kept", type, default, default) { DeclaringType = f.Holder };
        var note = new Property("Kept", type, default)
        {
            DeclaringType = f.Holder,
            Getter = new PropertyAccessor { IsAuto = true },
            Setter = new PropertyAccessor { IsAuto = true },
        };
        if(shape == "property")
        {
            f.Holder.PropertiesList.Add(note);
        }
        else
        {
            f.Holder.FieldsList.Add(kept);
        }

        var take = new Method("Take", f.Void, [new Parameter("value", type)], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        Statement handoff = Run(f.Call(take, read()));
        Expression fresh = shape == "struct" ? Made(present) : f.New(7, f.Shared);
        var store = new AssignmentExpression(HandBuiltModel.Node(), read(), fresh, type, isCoalescing: true);
        var drop = f.HolderDrop(HandBuiltModel.Block(conditional ? f.If(HandBuiltModel.Block(handoff)) : handoff, Run(store)));

        var emitted = EmittedMethod(drop, f.Holder);

        Assert.Matches(@"ref (?<flag>__e\d+)\)[^@]*if \([^\n]* is null\)\n\s*\{[^{}]*(\{[^{}]*\}[^{}]*)*\n\s*\k<flag> = true;\n\s*\}[^@]*finally\n\s*\{\n\s*if \(\k<flag>\)", emitted);
        Assert.DoesNotContain("MistOwnership.Taken(", emitted, StringComparison.Ordinal);

        Expression read()
        {
            return shape == "property" ? new PropertyReferenceExpression(HandBuiltModel.Node(), note) : Ref(kept);
        }
    }

    [Theory]
    [InlineData(false, @"\((__e\d+), (__e\d+)\) = \(true, false\);")]
    [InlineData(true, @"\((__e\d+), (__e\d+)\) = \(true, \1\);")]
    public void ASwapWritesTheFlagsItsFieldsExchanged(bool conditional, string flags)
    {
        var kept = new Field("Kept", f.Shared, default, default) { DeclaringType = f.Holder };
        var other = new Field("Other", f.Shared, default, default) { DeclaringType = f.Holder };
        f.Holder.FieldsList.AddRange([kept, other]);
        var take = new Method("Take", f.Void, [new Parameter("value", f.Shared)], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        Statement handoff = Run(f.Call(take, Ref(kept)));
        var swap = new SwapExpression(HandBuiltModel.Node(), Ref(kept), Ref(other), f.Void);
        var drop = f.HolderDrop(HandBuiltModel.Block(conditional ? f.If(HandBuiltModel.Block(handoff)) : handoff, Run(swap)));

        Assert.Matches(@"Swap\(ref this\.Kept, ref this\.Other\);\s+" + flags, EmittedMethod(drop, f.Holder));
    }

    [Theory]
    [InlineData("call", "MistOwnership.Ended(Sink.Make()")]
    [InlineData("new", "MistOwnership.Ended(new Token(")]
    public void APlanMarkedFreshValueEndsThroughTheSameRelease(string shape, string lead)
    {
        Expression value = shape == "call" ? f.Call(f.Make) : f.New(3);
        var plan = new LifetimePlan(new Dictionary<LocalVariable, LocalDeclarationStatement>());
        plan.EndAtStatement(value);
        using var active = LifetimeLowering.Enter(plan);
        LifetimeLowering.Reset();

        var emitted = Emitted(HandBuiltModel.Block(Run(value)));

        Assert.StartsWith(lead, emitted);
        Assert.Equal(2, emitted.Split(".Drop()", StringSplitOptions.None).Length);
        Assert.True(LifetimeLowering.Used());
    }

    [Fact]
    public void EachArmOfASwitchRunAsAStatementEndsItsOwnResult()
    {
        var first = new ReplaceExpression(HandBuiltModel.Node(), Ref(f.Local("slot")), f.New(1), f.Token);
        var second = new ReplaceExpression(HandBuiltModel.Node(), Ref(f.Local("slot")), f.New(2), f.Token);
        var plan = new LifetimePlan(new Dictionary<LocalVariable, LocalDeclarationStatement>());
        plan.EndAtStatement(first);
        plan.EndAtStatement(second);
        using var active = LifetimeLowering.Enter(plan);

        var emitted = Emitted(HandBuiltModel.Block(Run(f.Selected("switch", first, second))));

        Assert.StartsWith("switch (", emitted);
        Assert.Equal(3, emitted.Split("MistOwnership.Ended(", StringSplitOptions.None).Length);
        Assert.DoesNotContain("_ = MistOwnership", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void ANestedSwitchRunAsAStatementEndsEachArmAsAStatement()
    {
        var arms = new[] { f.New(1), f.New(2), f.New(3) };
        var plan = new LifetimePlan(new Dictionary<LocalVariable, LocalDeclarationStatement>());
        foreach(var arm in arms)
        {
            plan.EndAtStatement(arm);
        }

        using var active = LifetimeLowering.Enter(plan);

        var emitted = Emitted(HandBuiltModel.Block(Run(f.Selected("switch", f.Selected("switch", arms[0], arms[1]), arms[2]))));

        Assert.Equal(4, emitted.Split("MistOwnership.Ended(", StringSplitOptions.None).Length);
        Assert.DoesNotContain("= MistOwnership.Ended", emitted, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ADiscardedCoalesceWithANamedLeftRunsItsRightOnlyWhereTheLeftIsAbsent(bool owned)
    {
        var maybe = Ref(f.Local("maybe", f.Optional(owned ? f.Token : f.Int32)));
        Expression right = owned ? f.New(2) : HandBuiltModel.Literal(f.Int32, 3);
        var plan = new LifetimePlan(new Dictionary<LocalVariable, LocalDeclarationStatement>());
        if(owned)
        {
            plan.EndAtStatement(right);
        }

        using var active = LifetimeLowering.Enter(plan);

        var emitted = Emitted(HandBuiltModel.Block(Run(new CoalesceExpression(HandBuiltModel.Node(), maybe, right, right.Type))));

        Assert.StartsWith("if (maybe is null)", emitted);
        Assert.Contains(owned ? "MistOwnership.Ended(new Token(2)" : "_ = 3;", emitted, StringComparison.Ordinal);
        Assert.DoesNotContain(" ?? ", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void APlanMarkedTaggedCoalesceReleasesTheSelectedTemporaryOnce()
    {
        var gauge = f.DisciplinedValue("struct", SubstructuralDiscipline.Linear);
        var engine = HandBuiltModel.OwnedClass("Engine");
        var optional = new UnionType([engine, gauge, f.Void]);
        var payload = new UnionType([engine, gauge]);
        var modifiers = new MemberModifiers { IsStatic = true };
        var maybe = f.Call(new Method("Maybe", optional, [], modifiers) { DeclaringType = f.Sink });
        var fallback = f.Call(new Method("Fallback", payload, [], modifiers) { DeclaringType = f.Sink });
        var choice = new CoalesceExpression(HandBuiltModel.Node(), maybe, fallback, payload);
        var plan = new LifetimePlan(new Dictionary<LocalVariable, LocalDeclarationStatement>());
        plan.EndAtStatement(choice);
        using var active = LifetimeLowering.Enter(plan);

        var emitted = Emitted(HandBuiltModel.Block(Run(choice)));

        Assert.Matches("""
            ^Union_Engine_Value (?<result>__e\d+);
            if \(Sink\.Maybe\(\) is \{ IsVoid: false \} (?<present>__e\d+)\)
            \{
                \k<result> = \k<present>\.WithoutVoid\(\);
            \}
            else
            \{
                \k<result> = Sink\.Fallback\(\);
            \}
            \k<result>\.Drop\(\);$
            """.ReplaceLineEndings("\n"), emitted);
    }

    [Fact]
    public void ADiscardedTaggedCoalesceReleasesItsChainedLeftOnlyWhenItSelectsTheTemporary()
    {
        var gauge = f.DisciplinedValue("struct", SubstructuralDiscipline.Linear);
        var engine = HandBuiltModel.OwnedClass("Engine");
        var optional = new UnionType([engine, gauge, f.Void]);
        var payload = new UnionType([engine, gauge]);
        var modifiers = new MemberModifiers { IsStatic = true };
        var named = Ref(f.Local("named", optional));
        var maybe = f.Call(new Method("Maybe", optional, [], modifiers) { DeclaringType = f.Sink });
        var fallback = Ref(f.Local("fallback", payload));
        var left = new CoalesceExpression(HandBuiltModel.Node(), named, maybe, optional);
        var choice = new CoalesceExpression(HandBuiltModel.Node(), left, fallback, payload);
        var plan = new LifetimePlan(new Dictionary<LocalVariable, LocalDeclarationStatement>());
        plan.EndWhenSelected(maybe);
        using var active = LifetimeLowering.Enter(plan);

        var emitted = Emitted(HandBuiltModel.Block(Run(choice)));

        Assert.Matches("""
            ^bool (?<release>__e\d+);
            Union_Engine_Value_Void (?<left>__e\d+);
            if \(named is \{ IsVoid: false \} (?<named>__e\d+)\)
            \{
                \k<left> = \k<named>;
                \k<release> = false;
            \}
            else
            \{
                \k<left> = Sink\.Maybe\(\);
                \k<release> = true;
            \}
            if \(\(\k<left>\) is \{ IsVoid: false \} (?<selected>__e\d+)\)
            \{
                if \(\k<release>\)
                \{
                    \k<selected>\.Drop\(\);
                \}
            \}
            else
            \{
                _ = fallback;
            \}$
            """.ReplaceLineEndings("\n"), emitted);
    }

    [Fact]
    public void ADiscardedSwitchOfValuesRunsItsArmsAsStatements()
    {
        using var active = LifetimeLowering.Enter(new LifetimePlan(new Dictionary<LocalVariable, LocalDeclarationStatement>()));

        var emitted = Emitted(HandBuiltModel.Block(Run(f.Selected("switch", f.Call(f.Risky), f.Call(f.Risky)))));

        Assert.StartsWith("switch (", emitted);
        Assert.Equal(3, emitted.Split("Sink.Risky();", StringSplitOptions.None).Length);
    }

    [Fact]
    public void AnExpressionBodiedGetterHoldsAFreshReceiverUntilItsBodyEnds()
    {
        var getter = new PropertyAccessor { ExpressionBody = f.CallOn(f.New(1), conditional: false) };
        var property = new Property("Read", f.Int32, default) { Getter = getter, DeclaringType = f.Sink };
        var writer = new CSharpWriter();
        BodyEmitter.ResetTemporaries();

        AccessorEmitter.Emit(getter, property, isSetter: false, isReadonly: false, writer, new DiagnosticBag(), f.Int32);
        var emitted = writer.ToString();

        Assert.Contains("MistOwnership.Taken(", emitted, StringComparison.Ordinal);
        Assert.True(emitted.IndexOf("finally", StringComparison.Ordinal) < emitted.IndexOf(".Drop();", StringComparison.Ordinal));
    }

    [Fact]
    public void AVoidLambdasEndedResultIsItsBody()
    {
        var replace = new ReplaceExpression(HandBuiltModel.Node(), Ref(f.Local("slot")), f.New(1), f.Token);
        var lambda = new LambdaExpression(HandBuiltModel.Node(), [], replace, null, false, f.Model.Interner.GetOrCreateFunctionType([], f.Void));
        var plan = new LifetimePlan(new Dictionary<LocalVariable, LocalDeclarationStatement>());
        plan.EndAtStatement(replace);
        using var active = LifetimeLowering.Enter(plan);

        var emitted = Emitted(HandBuiltModel.Block(Declare(f.Local("reset", lambda.Type), lambda)));

        Assert.Contains("() => MistOwnership.Ended(MistExchange.Replace", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void ADiscardedReplaceOfATaskIsAwaitedNotWaitedOn()
    {
        var replace = new ReplaceExpression(HandBuiltModel.Node(), Ref(f.Local("pending", f.Task)), Fresh(f.Task), f.Task);
        using var active = LifetimeLowering.Enter(new LifetimePlan(new Dictionary<LocalVariable, LocalDeclarationStatement>()));

        var emitted = Emitted(HandBuiltModel.Block(Run(replace)));

        Assert.Contains("await ", emitted, StringComparison.Ordinal);
        Assert.DoesNotContain("MistOwnership.Ended", emitted, StringComparison.Ordinal);
        Assert.DoesNotContain("GetResult()", emitted, StringComparison.Ordinal);
    }
}