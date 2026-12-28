using System.Collections.Immutable;
using Mist.Backends.CSharpTranspiler.Emitter.Cleanup;
using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Backends.CSharpTranspiler.Emitter.Storage;
using Mist.Backends.CSharpTranspiler.Emitter.Tree;
using Mist.Backends.CSharpTranspiler.Emitter.Waits;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend.Emitter.Tree;

public sealed class CleanupTreeTests
{
    private static readonly CsNamed Integer = new("System", "Int32");
    private static readonly CsNamed Truth = new("System", "Boolean");
    private static readonly CsNamed Pending = new("System.Threading.Tasks", "Task");
    private static readonly CsNamed Holder = new("Probe", "Ledger");

    private readonly ClassType number = HandBuiltModel.Class("Int32");
    private readonly ClassType truth = HandBuiltModel.Class("Boolean");
    private readonly ClassType task = HandBuiltModel.Class("Task");
    private readonly ClassType ledger = HandBuiltModel.Class("Ledger");
    private readonly Dictionary<MethodKey, CsSignature> signatures = [];

    private TreeBuilder Builder()
    {
        var types = ImmutableDictionary<IMistType, CsType>.Empty.Add(number, Integer).Add(truth, Truth).Add(task, Pending).Add(ledger, Holder);
        var analysis = new AnalyzedProgram(new ClosedProgram(null, [], [], []), [], []);
        return new TreeBuilder(new Representation(analysis, types, ImmutableDictionary<IMistType, OptionalStorage>.Empty,
            signatures.ToImmutableDictionary(), ImmutableDictionary<IMistType, FunctionStorage>.Empty,
            ImmutableDictionary<IMistType, TypeLayout>.Empty));
    }

    private static LoweredLocal Local(string name, IMistType type, LoweredLocalKind kind = LoweredLocalKind.Declared)
    {
        return new LoweredLocal(name, type, kind, name);
    }

    private static LoweredBlock Block(params LoweredStatement[] steps)
    {
        var block = new LoweredBlock("block");
        block.Statements.AddRange(steps);
        return block;
    }

    [Fact]
    [Trait("Tier", "2")]
    public void SynchronousWaitsKeepTheirConventionInsideACleanup()
    {
        var held = Local("held", task);
        var wait = new Suspend("held", new Copy("held", new LocalValue("held", held)), null);
        var region = new OnExit("held", Block(), Block(wait));

        var tree = Builder().Block(Block(region), blocks: true);

        var guarded = Assert.IsType<CsTry>(Assert.Single(tree.Statements));
        Assert.True(guarded.Finally.Statements is [CsEvaluate
        {
            Value: CsCall
            {
                Target: CsMember
                {
                    Name: "GetResult",
                    Receiver: CsCall { Target: CsMember { Name: "GetAwaiter", Receiver: CsVariable { Local.Hint: "held" } } },
                }
            }
        }]);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void EveryWayOutOfAHeldRegionPassesThroughItsCleanupAndTheCleanupCanWait()
    {
        var held = Local("held", task);
        var flag = Local("flag", truth, LoweredLocalKind.Parameter);
        var early = new Branch("if", new LocalValue("if", flag), Block(new Return("early", new Constant("early", 1, number))), null);
        var release = new Release("held", new LocalPlace("held", held), Block(new Suspend("held", new Copy("held", new LocalValue("held", held)), null)));
        var region = new OnExit("held", Block(early, new Break("break"), new Return("late", new Constant("late", 2, number))), Block(release));

        var tree = Builder().Block(Block(region));

        var guarded = Assert.IsType<CsTry>(Assert.Single(tree.Statements));
        Assert.True(guarded.Body.Statements is [CsIf { Then.Statements: [CsReturn { Value: CsLiteral { Value: 1 } }], Else: null }, CsBreak, CsReturn { Value: CsLiteral { Value: 2 } }]);
        var action = Assert.IsType<CsBlock>(Assert.Single(guarded.Finally.Statements));
        Assert.True(action.Statements is [CsEvaluate { Value: CsAwait { Work: CsVariable { Local.Hint: "held" } } }]);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void NestedRegionsCleanUpInnermostFirstAndAGuardStaysInsideItsCleanup()
    {
        var outer = Local("outer", task);
        var inner = Local("inner", task);
        var owns = Local("owns", truth, LoweredLocalKind.OwnershipFlag);
        static Release ending(LoweredLocal local)
        {
            return new Release(local.Name, new LocalPlace(local.Name, local), Block(new Suspend(local.Name, new Copy(local.Name, new LocalValue(local.Name, local)), null)));
        }

        var guard = new Branch("guard", new LocalValue("guard", owns), Block(ending(inner)), null);
        var nested = new OnExit("inner", Block(new Return("out", null)), Block(guard));
        var region = new OnExit("outer", Block(nested), Block(ending(outer)));

        var cleaned = TreeCleanup.Clean(new CsMethod(default, new CsSignature(Holder, "Leave", new CsVoid(), true, [], true), [], null, Builder().Block(Block(region))));

        var first = Assert.IsType<CsTry>(Assert.Single(cleaned.Body.Statements));
        var second = Assert.IsType<CsTry>(Assert.Single(first.Body.Statements));
        Assert.True(second.Body.Statements is [CsReturn { Value: null }]);
        Assert.True(second.Finally.Statements is [CsIf { Condition: CsVariable { Local.Hint: "owns" }, Then.Statements: [CsEvaluate { Value: CsAwait { Work: CsVariable { Local.Hint: "inner" } } }] }]);
        Assert.True(first.Finally.Statements is [CsEvaluate { Value: CsAwait { Work: CsVariable { Local.Hint: "outer" } } }]);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AWaitDeclaresItsResultFromTheWorkItWaitsFor()
    {
        var owner = HandBuiltModel.Class("Ledger");
        var callee = MethodKey.Plain(new Method("Slow", number, [], new MemberModifiers { IsStatic = true }) { DeclaringType = owner });
        signatures.Add(callee, new CsSignature(Holder, "Slow", new CsConstructed(Pending, [Integer]), true, [], true));
        var result = Local("result", number);

        var tree = Builder().Block(Block(new Suspend("wait", new Call("wait", callee, null, [], number), result)));

        Assert.True(tree.Statements is [CsDeclarationStatement { Local.Hint: "result", Initial: CsAwait { Work: CsCall { Target: CsMember { Name: "Slow", Receiver: CsTypeName } } } }]);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AChosenPlaceIsOneExpressionOverTheChoiceAndItsCandidates()
    {
        var left = new Field("Left", number, default, default) { DeclaringType = ledger };
        var right = new Field("Right", number, default, default) { DeclaringType = ledger };
        var first = Local("first", ledger);
        var second = Local("second", ledger);
        var choice = Local("choice", number);
        var chosen = new ChosenPlace("chosen", new LocalValue("chosen", choice),
            [new MemberPlace("left", new LocalValue("left", first), left, number), new MemberPlace("right", new LocalValue("right", second), right, number)], number);

        var tree = Builder().Block(Block(new Store("write", chosen, new Constant("write", 7, number))));

        var write = Assert.IsType<CsAssign>(Assert.Single(tree.Statements));
        Assert.True(write.Target is CsChoose
        {
            Condition: CsBinary { Kind: CsBinaryKind.Equal, Left: CsVariable { Local.Hint: "choice" }, Right: CsLiteral { Value: 0 } },
            Then: CsMember { Name: "Left", Receiver: CsVariable { Local.Hint: "first" } },
            Else: CsMember { Name: "Right", Receiver: CsVariable { Local.Hint: "second" } },
        });
    }
}