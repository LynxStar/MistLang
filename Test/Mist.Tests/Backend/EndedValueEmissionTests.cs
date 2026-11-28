using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Backend;

/// <summary>
/// The lowering of values an operator or an assignment ends with no holder of its own (ownership-v3 Requirements 8.4 to 8.6,
/// 19.1): an unused replace result is held and ended at the end of its own statement, an overwritten field or lent slot
/// ends what it held once the store is made, a take ends its receiver's old value before its store, an initializer entry
/// ends what the constructor stored, and a subclass drops through its base's drop.
/// </summary>
public sealed class EndedValueEmissionTests
{
    private readonly LifetimeFragments f = new();

    [Fact]
    [Trait("Tier", "2")]
    public void AnUnusedReplaceEndsItsOldValueAtTheEndOfItsOwnStatement()
    {
        var c = f.Local("c");

        var emitted = Emitted(HandBuiltModel.Block(Declare(c, f.New(4)), Run(Replace(Ref(c), f.New(7))), Run(f.Call(f.Peek, Ref(c)))));

        Assert.Matches(
            @"Token (?<t>__e\d+) = default!;\s*var (?<f>__e\d+) = false;\s*try\s*\{\s*MistOwnership\.Taken\(\k<t> = .*MistExchange\.Replace<Token>\(new Token\(7\), ref c\).*, ref \k<f>\);\s*\}\s*finally\s*\{\s*if \(\k<f>\)\s*\{\s*\k<f> = false; \k<t>\.Drop\(\);\s*\}\s*\}\s*Sink\.Peek\(c\);",
            emitted);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AReplaceLentByADeclarationEndsBeforeTheNextStatement()
    {
        var c = f.Local("c");
        var n = f.Local("n", f.Int32);
        var count = new Method("Count", f.Int32, [Tiered("t", f.Token, OwnershipKind.Frozen)], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };

        var emitted = Emitted(HandBuiltModel.Block(Declare(c, f.New(4)), Declare(n, f.Call(count, Replace(Ref(c), f.New(8)))), Run(f.Call(f.Peek, Ref(c)))));

        Assert.Matches(
            @"int n = Sink\.Count\(MistOwnership\.Taken\((?<t>__e\d+) = .*, ref (?<f>__e\d+)\)\);\s*if \(\k<f>\)\s*\{\s*\k<f> = false;\s*\k<t>\.Drop\(\);\s*\}\s*Sink\.Peek\(c\);",
            emitted);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AFieldStoreOutsideItsTypesDropEndsWhatTheFieldHeldOnceTheStoreIsMade()
    {
        var set = Instance("Set", Run(Store(f.First, f.New(2))));

        Assert.Matches(
            @"Token (?<made>__e\d+) = new Token\(2\);\s*var (?<old>__e\d+) = this\.First;\s*this\.First = \k<made>;\s*if \(\k<old> is not null\) \{ \k<old>\.Drop\(\); \}",
            EmittedMethod(set, f.Holder));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AStoreInALentSlotEndsTheCallersOldValue()
    {
        var slot = new Parameter("s", f.Token, new ParameterModifier(IsReadonly: false, IsRef: true, OwnershipKind.Borrowed));
        var reset = f.Function("Reset", HandBuiltModel.Block(Run(Assign(Ref(slot).Local, f.New(2)))), slot);

        Assert.Matches(@"s = (?<made>__e\d+);\s*if \((?<old>__e\d+) is not null\) \{ \k<old>\.Drop\(\); \}", EmittedMethod(reset));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AStoreInsideAnExpressionEndsTheOldValueWithoutAFlagWhenTheLocationIsNoHome()
    {
        var set = Instance("Set", Run(f.Call(f.Peek, Store(f.First, f.New(2)))));

        Assert.Matches(
            @"Sink\.Peek\(MistOwnership\.Replaced\(ref this\.First, new Token\(2\), static (?<old>__e\d+) => \{ \k<old>\.Drop\(\); \}\)\);",
            EmittedMethod(set, f.Holder));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ATakeEndsItsReceiversOldValueBeforeItsStore()
    {
        var a = f.Local("a", f.Optional(f.Token));
        var b = f.Local("b", f.Optional(f.Token));
        var take = new ReplaceExpression(HandBuiltModel.Node(), Ref(b), new DefaultExpression(HandBuiltModel.Node(), b.Type), b.Type, isTake: true);

        var emitted = Emitted(HandBuiltModel.Block(Declare(a, f.New(1)), Declare(b, f.New(2)), Run(Assign(a, take))));

        Assert.Matches(@"var (?<old>__e\d+) = a;[^;]*;\s*(?:var (?<held>__e\d+) = [^;]*;\s*)?(?:[^;]*= false;\s*)?(?:if \([^)]*\)\s*\{\s*)?\k<old>\?\.Drop\(\);[\s\S]*a = ", emitted);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AnInitializerEntryEndsWhatTheConstructorStoredInTheField()
    {
        var entry = new ObjectInitializerAssignment(HandBuiltModel.Node(), "First", f.New(5), f.Token, member: new FieldResult(f.First, f.Holder, []));
        var made = new NewExpression(HandBuiltModel.Node(), f.Holder, [HandBuiltModel.Literal(f.Int32, 1)], f.Holder.ConstructorsList[0], [entry], [f.Int32]);

        Assert.Matches(
            @"MistOwnership\.Initialized\(new Holder\(1\), new Token\(5\), static \(ref Holder (?<t>__e\d+), Token (?<v>__e\d+)\) => MistOwnership\.Replaced\(ref \k<t>\.First, \k<v>, static (?<old>__e\d+) => \{ \k<old>\.Drop\(\); \}\)\)",
            Emitted(HandBuiltModel.Block(Run(f.Call(f.Taking("Keep", f.Holder), made)))));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void ASubclassWithNoDroppableFieldsOfItsOwnDropsThroughItsBase()
    {
        var sub = HandBuiltModel.Class("Sub", f.Holder);
        sub.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Linear };
        var widened = HandBuiltModel.Class("Widened", f.Holder);
        widened.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Linear };
        widened.FieldsList.Add(new Field("Extra", f.Token, OwnershipKind.Unrestricted, default) { DeclaringType = widened });
        var writer = new CSharpWriter();
        var any = false;

        DropEmitter.Emit(widened, writer, ref any);

        Assert.Equal("Drop", DropInsertion.ExitAction(sub));
        Assert.Same(f.Holder, DropInsertion.InheritedDrop(sub));
        Assert.False(DropInsertion.SynthesizesDrop(sub));
        Assert.Matches(@"void Drop\(\)\s*\{\s*this\.Extra\.Drop\(\);\s*base\.Drop\(\);\s*\}", writer.ToString());
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AStatementThatDiscardsAReplacedTaskCompletesIt()
    {
        var pending = f.Local("pending", f.ValueTask);
        var replace = new ReplaceExpression(HandBuiltModel.Node(), Ref(pending), f.Call(f.Producing(f.ValueTask)), f.ValueTask);
        var swap = new ReplaceExpression(HandBuiltModel.Node(), Ref(f.Local("t")), f.New(1), f.Token);

        Assert.True(DropInsertion.IsDiscardedTask(replace));
        Assert.False(DropInsertion.IsDiscardedTask(swap));
        Assert.Equal("MistTasks.Complete(old);", DropInsertion.EndChain("old", f.ValueTask, blocking: true));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AnUnusedReplaceOfATaskIsCompletedAtTheEndOfItsOwnStatement()
    {
        var pending = f.Local("pending", f.ValueTask);
        var produce = f.Producing(f.ValueTask);

        var emitted = Emitted(HandBuiltModel.Block(Declare(pending, f.Call(produce)), Run(Replace(Ref(pending), f.Call(produce))), Run(f.Call(f.Peek, f.New(1)))));

        Assert.Matches(
            @"MistOwnership\.Taken\((?<t>__e\d+) = .*MistExchange\.Replace<.*?>\(Sink\.Produce\(\), ref pending\).*, ref (?<f>__e\d+)\);\s*\}\s*finally\s*\{\s*if \(\k<f>\)\s*\{\s*\k<f> = false; await \k<t>;\s*\}\s*\}\s*Token __e\d+ = default!;[\s\S]*Sink\.Peek",
            emitted);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AnUnusedReplaceThatIsAForLoopIteratorEndsItsOldValueInPlace()
    {
        var c = f.Local("c");
        var loop = new ProgramModel.Model.Statements.ForStatement(null, f.Condition(), Replace(Ref(c), f.New(7)), HandBuiltModel.Block());

        Assert.Matches(
            @"for \(; flag; .*MistOwnership\.Ended\(MistExchange\.Replace<Token>\(new Token\(7\), ref c\), static (?<old>__e\d+) => \{ \k<old>\.Drop\(\); \}\).*\)\s*\{\s*\}",
            Emitted(HandBuiltModel.Block(Declare(c, f.New(4)), loop)));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AStoreReadsTheOldValueOnlyOnceItsValueHasRun()
    {
        var set = Instance("Set", Run(Store(f.First, Replace(Ref(f.First), f.New(9)))));

        Assert.Matches(
            @"Token (?<made>__e\d+) = MistExchange\.Replace<Token>\(new Token\(9\), ref this\.First\);\s*var (?<old>__e\d+) = this\.First;\s*this\.First = \k<made>;",
            EmittedMethod(set, f.Holder));
    }

    private static ReplaceExpression Replace(Expression slot, Expression value)
    {
        return new ReplaceExpression(HandBuiltModel.Node(), slot, value, slot.Type);
    }

    private Method Instance(string name, params ProgramModel.Model.Statements.Statement[] statements)
    {
        var method = new Method(name, f.Void, [], default) { DeclaringType = f.Holder, Body = HandBuiltModel.Block(statements), DeclarationNode = HandBuiltModel.Node() };
        f.Holder.MethodsList.Add(method);
        return method;
    }
}