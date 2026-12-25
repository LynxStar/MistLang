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
public sealed class SlotHandoffEmissionTests
{
    private readonly LifetimeFragments f = new();
    private readonly LocalVariable box;

    public SlotHandoffEmissionTests()
    {
        box = new LocalVariable("box", f.Holder);
    }

    [Theory]
    [InlineData(false, "read", 1, 0)]
    [InlineData(true, "read", 1, 0)]
    [InlineData(false, "replace", 0, 1)]
    [InlineData(true, "replace", 0, 1)]
    [InlineData(false, "switch", 1, 1)]
    [InlineData(true, "switch", 1, 1)]
    [InlineData(false, "coalesce", 1, 1)]
    [InlineData(true, "coalesce", 1, 1)]
    public void OnlyAPlainReadOfASlotIsPassedWithoutItsRelease(bool property, string argument, int aliases, int replaced)
    {
        var read = Slot(property, f.Optional(f.Shared));
        var take = Take();
        var passed = argument switch
        {
            "read" => read(),
            "replace" => Emptied(read()),
            _ => f.Selected(argument, read(), Emptied(read())),
        };

        var emitted = Emit(take, passed, Run(f.Call(take, read())));
        var lines = emitted.Split("Take(", StringSplitOptions.None);

        Assert.Equal(aliases, lines[1].Split(", false)", StringSplitOptions.None).Length - 1);
        Assert.Equal(replaced, lines[1].Split("Replace", StringSplitOptions.None).Length - 1);
    }

    [Fact]
    public void AParameterThatMayHoldAnAliasReleasesOnlyWhatItWasGiven()
    {
        var take = Take();
        var read = Slot(property: false, f.Optional(f.Shared));

        _ = Emit(take, read(), out var callee);

        Assert.Matches(@"var (?<state>\S+) = ǀconstructionCall\.HasArgument\(0\);[\s\S]*if \(\k<state>\) \{ value\?\.Drop\(\); \}", callee);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ADisplacedValueIsHeldUntilTheCallIsEntered(bool property)
    {
        var read = Slot(property, f.Optional(f.Shared));
        var take = Take(new Parameter("count", f.Int32));
        var result = new ResultModel();
        var attempt = new Method("Attempt", result.Result(f.Int32, result.Text), [], new MemberModifiers { IsStatic = true });
        var later = result.Propagate(f.Call(attempt), attempt.ReturnType);

        var emitted = Emit(take, Emptied(read()), out _, [later]);

        Assert.Equal(2, emitted.Split("Replace", StringSplitOptions.None).Length);
        Assert.Matches(@"Replace[^\n]*\n[\s\S]*Attempt\(\)[\s\S]*Take\([\s\S]*finally[\s\S]*\.Drop\(\);", emitted);
    }

    [Theory]
    [InlineData(Accessibility.Public, "internal")]
    [InlineData(Accessibility.Private, "private")]
    [InlineData(Accessibility.Protected, "private protected")]
    public void AReplacedPropertyIsStoredInAFieldTheReplaceCanReach(Accessibility accessibility, string modifier)
    {
        var read = Slot(property: true, f.Int32, accessibility);
        var property = Assert.Single(f.Holder.PropertiesList);
        var replace = new ReplaceExpression(HandBuiltModel.Node(), read(), HandBuiltModel.Literal(f.Int32, 9), f.Int32);
        _ = Hosted(Run(replace));
        f.AddSourceTypes(f.Holder, f.Sink);

        Assert.Null(BackingStorage.DeclaredField(property));
        using var replaced = ReplacedProperties.Enter(f.Model.Model);
        var storage = BackingStorage.DeclaredField(property);
        var writer = new CSharpWriter();
        PropertyEmitter.Emit(property, emitReadonly: false, readonlyGetter: false, writer, new DiagnosticBag());

        Assert.NotNull(storage);
        Assert.Contains($"{modifier} int {storage}", writer.ToString(), StringComparison.Ordinal);
        Assert.Equal($"MistExchange.Replace<int>(9, ref box.{storage});", Emitted(HandBuiltModel.Block(Run(replace))));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ADiscardedReplaceInAnUntrackedStructEndsTheDisplacedValue(bool property)
    {
        var holder = HandBuiltModel.Struct("Loose");
        holder.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant };
        var packed = f.RelevantStruct("Packed");
        var type = f.Optional(packed);
        var local = new LocalVariable("box", holder);
        var replace = new ReplaceExpression(HandBuiltModel.Node(), Read(holder, local, property, type, Accessibility.Public)(), Made(packed), type);
        _ = Hosted(Run(replace));
        f.AddSourceTypes(holder, packed, f.Sink);
        var plan = new LifetimePlan(new Dictionary<LocalVariable, LocalDeclarationStatement>());
        plan.EndAtStatement(replace);

        using var replaced = ReplacedProperties.Enter(f.Model.Model);
        using var construction = ConstructionLowering.Enter();
        using var lifetime = LifetimeLowering.Enter(plan);
        var emitted = Emitted(HandBuiltModel.Block(Run(replace)));

        Assert.Equal(2, emitted.Split("MistExchange.Replace<", StringSplitOptions.None).Length);
        Assert.Matches(@"^MistConstruction\.Release\(.*Drop\(", emitted);
    }

    private static ReplaceExpression Emptied(Expression slot)
    {
        return new ReplaceExpression(HandBuiltModel.Node(), slot, new VoidLiteralExpression(HandBuiltModel.Node(), VoidReading.Absence, slot.Type), slot.Type);
    }

    private Method Take(params Parameter[] later)
    {
        var take = new Method("Take", f.Void, [new Parameter("value", f.Optional(f.Shared)), .. later], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = f.Sink,
            Body = HandBuiltModel.Block(),
            DeclarationNode = HandBuiltModel.Node(),
        };
        f.Sink.MethodsList.Add(take);
        return take;
    }

    private Func<MemberAccessExpression> Slot(bool property, IMistType type, Accessibility accessibility = Accessibility.Public)
    {
        return Read(f.Holder, box, property, type, accessibility);
    }

    private static Func<MemberAccessExpression> Read(ConcreteType holder, LocalVariable local, bool property, IMistType type, Accessibility accessibility)
    {
        if(property)
        {
            var kept = new Property("Kept", type, new MemberModifiers { Accessibility = accessibility })
            {
                DeclaringType = holder,
                Getter = new PropertyAccessor { IsAuto = true },
                Setter = new PropertyAccessor { IsAuto = true },
            };
            holder.PropertiesList.Add(kept);
            return () => new MemberAccessExpression(HandBuiltModel.Node(), Ref(local), kept.Name, type, member: new PropertyResult(kept, holder, []));
        }

        var field = new Field("Kept", type, OwnershipKind.Unrestricted, new MemberModifiers { Accessibility = accessibility }) { DeclaringType = holder };
        holder.FieldsList.Add(field);
        return () => new MemberAccessExpression(HandBuiltModel.Node(), Ref(local), field.Name, type, member: new FieldResult(field, holder, []));
    }

    private Method Hosted(params Statement[] statements)
    {
        var caller = f.Function("Caller", HandBuiltModel.Block(statements));
        f.Sink.MethodsList.Add(caller);
        return caller;
    }

    private string Emit(Method take, Expression passed, params Statement[] others)
    {
        return Emit(take, passed, out _, [], others);
    }

    private string Emit(Method take, Expression passed, out string callee, Expression[]? later = null, Statement[]? others = null)
    {
        var caller = Hosted([Run(f.Call(take, [passed, .. later ?? []])), .. others ?? []]);
        f.AddSourceTypes(f.Holder, f.Shared, f.Sink);
        using var replaced = ReplacedProperties.Enter(f.Model.Model);
        using var construction = ConstructionLowering.Enter();
        ConstructionLowering.DiscoverCalls(f.Model.Model);
        var body = new CSharpWriter();
        MethodEmitter.Emit(take, emitReadonly: false, body, new DiagnosticBag());
        callee = body.ToString();
        return EmittedMethod(caller);
    }
}