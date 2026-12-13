using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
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

        Assert.StartsWith("global::MistOwnership.Ended(", emitted);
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
    [InlineData("call", "global::MistOwnership.Ended(Sink.Make()")]
    [InlineData("new", "global::MistOwnership.Ended(new Token(")]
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
        Assert.Equal(3, emitted.Split("global::MistOwnership.Ended(", StringSplitOptions.None).Length);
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

        Assert.Equal(4, emitted.Split("global::MistOwnership.Ended(", StringSplitOptions.None).Length);
        Assert.DoesNotContain("= global::MistOwnership.Ended", emitted, StringComparison.Ordinal);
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
        Assert.Contains(owned ? "global::MistOwnership.Ended(new Token(2)" : "_ = 3;", emitted, StringComparison.Ordinal);
        Assert.DoesNotContain(" ?? ", emitted, StringComparison.Ordinal);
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

        Assert.Contains("global::MistOwnership.Taken(", emitted, StringComparison.Ordinal);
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

        Assert.Contains("() => global::MistOwnership.Ended(global::MistExchange.Replace", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void ADiscardedReplaceOfATaskIsAwaitedNotWaitedOn()
    {
        var replace = new ReplaceExpression(HandBuiltModel.Node(), Ref(f.Local("pending", f.Task)), Fresh(f.Task), f.Task);
        using var active = LifetimeLowering.Enter(new LifetimePlan(new Dictionary<LocalVariable, LocalDeclarationStatement>()));

        var emitted = Emitted(HandBuiltModel.Block(Run(replace)));

        Assert.Contains("await ", emitted, StringComparison.Ordinal);
        Assert.DoesNotContain("global::MistOwnership.Ended", emitted, StringComparison.Ordinal);
        Assert.DoesNotContain("GetResult()", emitted, StringComparison.Ordinal);
    }
}