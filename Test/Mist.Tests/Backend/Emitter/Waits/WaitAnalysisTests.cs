using System.Collections.Immutable;
using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Backends.CSharpTranspiler.Emitter.Facts;
using Mist.Backends.CSharpTranspiler.Emitter.Waits;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend.Emitter.Waits;

[Trait("Tier", "1")]
public sealed class WaitAnalysisTests
{
    private readonly ClassType owner = HandBuiltModel.Class("Owner");
    private readonly ClassType nothing = HandBuiltModel.Class("Void");
    private readonly ClassType task = HandBuiltModel.Class("Pending");
    private readonly List<ClosedMember> members = [];

    private sealed class Answers(ImmutableHashSet<MethodKey> members, ImmutableHashSet<IMistType> types,
        Func<Operation, bool> suspends, Func<MethodKey, LoweredFunction, bool>? nested = null) : IWaitFacts
    {
        public ImmutableHashSet<MethodKey> Members => members;
        public ImmutableHashSet<IMistType> Types => types;

        public bool Suspends(MethodKey owner, Operation operation)
        {
            return suspends(operation);
        }

        public bool Waits(MethodKey owner, LoweredFunction function, IMistType? type)
        {
            return nested?.Invoke(owner, function) == true;
        }
    }

    private MethodKey Member(string name, MemberModifiers modifiers, params LoweredStatement[] steps)
    {
        var key = MethodKey.Plain(new Method(name, nothing, [], modifiers) { DeclaringType = owner });
        var block = new LoweredBlock(name);
        block.Statements.AddRange(steps);
        members.Add(new ClosedMember(new ClosedSignature(key, TypeSubstitution.Empty, nothing, [], null),
            new LoweredBody(name, [], null, block, new BodyReferences([], [], []))));
        return key;
    }

    private MethodKey Member(string name, params LoweredStatement[] steps)
    {
        return Member(name, default, steps);
    }

    private (AnalyzedProgram Analysis, Func<MethodKey, List<LoweredStatement>> Steps) Run(Answers answers)
    {
        var analysis = WaitAnalysis.Run(new ClosedProgram(null, [new ClosedType(owner, owner, new MemberTable(owner, null, [], [], [], []), [.. members], [])], [], []), answers);
        return (analysis, key => analysis.Program.Declarations.Single().Members.Single(member => member.Signature.Key == key).Body.Block.Statements);
    }

    private Suspend Wait()
    {
        return new Suspend("wait", new Copy("wait", new LocalValue("wait", Local("pending", task))), null);
    }

    private static LoweredLocal Local(string name, IMistType type)
    {
        return new LoweredLocal(name, type, LoweredLocalKind.Declared, name);
    }

    private static LoweredBlock Block(params LoweredStatement[] steps)
    {
        var block = new LoweredBlock("block");
        block.Statements.AddRange(steps);
        return block;
    }

    [Fact]
    public void ACallToAMemberThatWaitsBecomesAWaitThatDeclaresTheSameResult()
    {
        var waits = Member("Waits", Wait());
        var plain = Member("Plain");
        var result = Local("result", nothing);
        var caller = Member("Caller",
            new Declare("first", result, new Call("first", waits, null, [], nothing)),
            new Evaluate("second", new Call("second", waits, null, [], nothing)),
            new Evaluate("third", new Call("third", plain, null, [], nothing)));

        var (analysis, steps) = Run(new Answers([waits, caller], [], operation => operation is Call call && call.Target == waits));

        Assert.True(analysis.Waiting.SetEquals([waits, caller]));
        Assert.True(steps(caller) is [Suspend { Work: Call first } declared, Suspend { Work: Call, Result: null }, Evaluate { Operation: Call }]
            && first.Target == waits && declared.Result == result);
    }

    [Fact]
    public void ACallThatYieldsItsTaskWaitsOnlyWhereTheTaskIsWaitedFor()
    {
        var declared = Member("Declared", new MemberModifiers { IsAsync = true });
        var pending = Local("pending", task);
        var keeps = Member("Keeps", new Declare("call", pending, new Call("call", declared, null, [], task)));
        var settles = Member("Settles",
            new Declare("call", pending, new Call("call", declared, null, [], task)),
            new Suspend("wait", new Copy("wait", new LocalValue("wait", pending)), null));

        var (analysis, steps) = Run(new Answers([declared, settles], [], _ => false));

        Assert.True(analysis.Waiting.SetEquals([declared, settles]));
        Assert.True(steps(keeps) is [Declare { Initial: Call }]);
        Assert.True(steps(settles) is [Declare { Initial: Call }, Suspend { Work: Copy }]);
    }

    [Fact]
    public void RewritesWaitingCallsInsideBranchesAndAtEntry()
    {
        var place = new LocalPlace("held", Local("held", task));
        var cleans = Member("Cleans", new OnExit("held", Block(), Block(new Release("held", place, Block(Wait())))));
        var middle = Member("Middle", new Branch("if", new Constant("if", true, nothing), Block(new Evaluate("call", new Call("call", cleans, null, [], nothing))), null));
        var entry = Member("Main", new Evaluate("call", new Call("call", middle, null, [], nothing)));

        var (analysis, steps) = Run(new Answers([cleans, middle, entry], [], operation => operation is Call));

        Assert.True(analysis.Waiting.SetEquals([cleans, middle, entry]));
        Assert.True(steps(middle) is [Branch { Then.Statements: [Suspend { Work: Call }] }]);
        Assert.True(steps(entry) is [Suspend { Work: Call }]);
    }

    [Fact]
    public void RewritesInvocationsAndMarksFunctionsWithoutSuspendingCreation()
    {
        var shape = new FunctionType([], nothing);
        var other = new FunctionType([owner], nothing);
        var waiting = new LoweredFunction("waiting", [], Block(Wait()), nothing, []);
        var quiet = new LoweredFunction("quiet", [], Block(), nothing, []);
        var still = new LoweredFunction("still", [], Block(), nothing, []);
        var maker = Member("Maker",
            new Declare("a", Local("a", shape), new MakeFunction("a", waiting, shape)),
            new Declare("b", Local("b", shape), new MakeFunction("b", quiet, shape)),
            new Declare("c", Local("c", other), new MakeFunction("c", still, other)));
        var caller = Member("Caller", new Evaluate("call", new Invoke("call", new LocalValue("call", Local("f", shape)), [], nothing)));
        var apart = Member("Apart", new Evaluate("call", new Invoke("call", new LocalValue("call", Local("g", other)), [], nothing)));

        var (analysis, steps) = Run(new Answers([caller], [shape], operation => operation is Invoke invoke && invoke.Function.Type == shape,
            (key, function) => key == maker && (function == waiting || function == quiet)));

        Assert.True(analysis.Waiting.SetEquals([caller]));
        Assert.Same(shape, Assert.Single(analysis.WaitingFunctions));
        Assert.True(steps(caller) is [Suspend { Work: Invoke }]);
        Assert.True(steps(apart) is [Evaluate { Operation: Invoke }]);
        Assert.Equal([true, true, false], steps(maker).Select(step => ((MakeFunction)((Declare)step).Initial!).Function.Waits));
    }

    [Fact]
    public void StartedWorkThatWaitsLeavesTheBodyThatStartedItSynchronous()
    {
        var waits = Member("Waits", Wait());
        var work = new LoweredFunction("work", [], Block(new Evaluate("call", new Call("call", waits, null, [], nothing))), nothing, []);
        var starter = Member("Starter", new Declare("start", Local("pending", task), new Start("start", work, task)));

        var (analysis, steps) = Run(new Answers([waits], [], operation => operation is Call, (key, function) => key == starter && function == work));

        Assert.True(analysis.Waiting.SetEquals([waits]));
        Assert.True(steps(starter) is [Declare { Initial: Start { Work: { Waits: true, Block.Statements: [Suspend { Work: Call }] } } }]);
    }
}