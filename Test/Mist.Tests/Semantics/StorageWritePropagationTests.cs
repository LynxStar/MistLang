using Mist.ProgramModel.Construction.Binding.StorageWrites;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class StorageWritePropagationTests
{
    private readonly Signatures signatures = new();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheFixedPointIsWhatTheCallsReachInEveryDeclarationOrder(bool isCyclic)
    {
        for(var seed = 0; seed < 200; seed++)
        {
            var random = new Random(seed);
            var bodies = Enumerable.Range(0, 6).Select(_ => new Body(Parameters(3))).ToArray();

            for(var i = 0; i < bodies.Length; i++)
            {
                if(random.Next(3) == 0)
                {
                    bodies[i].Writes(bodies[i].Scope[random.Next(3)]);
                }

                for(var call = 0; call < 2; call++)
                {
                    var callee = isCyclic ? random.Next(bodies.Length) : random.Next(i + 1, bodies.Length + 1);

                    if(callee < bodies.Length)
                    {
                        var target = bodies[callee];
                        bodies[i].Calls(target.Member, false, target.Scope.ToDictionary(from => from, _ => new[] { bodies[i].Scope[random.Next(3)] }));
                    }
                }
            }

            var expected = bodies.Select(body => Reached(body, bodies)).ToArray();

            foreach(var order in new[] { bodies, [.. bodies.Reverse()], [.. bodies.OrderBy(_ => random.Next())] })
            {
                var solution = Solve(order);

                Assert.All(bodies, (body, i) => Assert.Equal(expected[i], [.. solution.WritesOf(body.Member, false)]));
                Assert.Equal(order.Select(body => body.Member), solution.Summaries.Select(summary => summary.Member));
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACallInheritsOnlyTheDirectionItUses(bool isStore)
    {
        var accessor = new Member();
        var load = new Body(Parameters(2), accessor);
        var store = new Body(load.Scope, accessor);
        load.Writes(load.Scope[0]);
        store.Writes(load.Scope[1]);
        var caller = new Body(Parameters(2));
        caller.Calls(accessor, isStore, Identity(load, caller));
        var solution = new StorageWriteSolution(signatures);
        solution.Add(caller.Member, false, caller);
        solution.Add(accessor, false, load);
        solution.Add(accessor, true, store);

        solution.Solve();

        Assert.Same(caller.Scope[isStore ? 1 : 0], Assert.Single(solution.WritesOf(caller.Member, false)));
        Assert.Empty(signatures.Asked);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACalleeWithoutASummaryAnswersFromItsSignatureInTheSameDirection(bool isStore)
    {
        var bodiless = new Member();
        var declared = Parameters(1)[0];
        signatures.Writes = [declared];
        var caller = new Body(Parameters(1));
        caller.Calls(bodiless, isStore, new() { [declared] = [caller.Scope[0]] });

        var solution = Solve(caller);

        Assert.Same(caller.Scope[0], Assert.Single(solution.WritesOf(caller.Member, false)));
        Assert.All(signatures.Asked, asked => Assert.Equal((bodiless, isStore), asked));
        Assert.Same(signatures.Writes, solution.WritesOf(bodiless, isStore));
    }

    [Fact]
    public void AParameterOutsideTheMembersScopeIsNotItsWrite()
    {
        var foreign = Parameters(1)[0];
        var callee = new Body(Parameters(1));
        callee.Writes(callee.Scope[0], foreign);
        var caller = new Body(Parameters(1));
        caller.Calls(callee.Member, false, new() { [callee.Scope[0]] = [foreign, caller.Scope[0]] });

        var solution = Solve(caller, callee);

        Assert.Same(callee.Scope[0], Assert.Single(solution.WritesOf(callee.Member, false)));
        Assert.Same(caller.Scope[0], Assert.Single(solution.WritesOf(caller.Member, false)));
    }

    [Fact]
    public void AConstructorAlsoWritesWhatItsSignatureTakesIn()
    {
        var type = HandBuiltModel.Class("Box");
        var scope = Parameters(2);
        signatures.Writes = [scope[1]];
        var constructor = new Body(scope, new Constructor("Box", type, [], DeclarationFragments.Public));
        var method = new Body(scope, new Method("Set", type, [], DeclarationFragments.Public));
        constructor.Writes(scope[0]);
        method.Writes(scope[0]);

        var solution = Solve(constructor, method);

        Assert.Equal([scope[1], scope[0]], solution.WritesOf(constructor.Member, false));
        Assert.Equal([scope[0]], solution.WritesOf(method.Member, false));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AParameterTakenByDefaultOrConstructedIsClosedOnceByEveryCallerUpTheChain(bool isConstructed)
    {
        var taker = new Body(Parameters(1));
        var relay = new Body(Parameters(1));
        var caller = new Body(Parameters(1));
        _ = (isConstructed ? taker.Built : taker.Taken).Add(taker.Scope[0]);
        relay.Calls(taker.Member, false, Identity(taker, relay));
        relay.Calls(relay.Member, false, Identity(relay, relay));
        caller.Calls(relay.Member, false, Identity(relay, caller));

        _ = Solve(caller, relay, taker);

        Assert.Equal([(0, taker.Scope[0], isConstructed), (1, relay.Scope[0], isConstructed)], relay.Closed);
        Assert.Equal([(0, relay.Scope[0], isConstructed)], caller.Closed);
        Assert.Empty(taker.Closed);
    }

    [Fact]
    public void AnEmptyAnswerIsKnownAndAnAnswerAskedForWhileSolvingIsDeferred()
    {
        var silent = new Body(Parameters(1));
        var ledger = new StorageWriteLedger();

        Assert.True(ledger.Begin());
        Assert.False(ledger.Begin());
        var reentered = ledger.Read(silent.Member, false);
        Assert.True(reentered.IsDeferred);
        Assert.Null(reentered.Writes);

        ledger.Settle(Solve(silent));
        Assert.True(ledger.Read(silent.Member, false).IsDeferred);
        ledger.End();

        var computed = ledger.Read(silent.Member, false);
        Assert.False(computed.IsDeferred);
        Assert.Empty(computed.Writes!);
        Assert.False(ledger.Begin());
    }

    [Fact]
    public void ASolveThatDidNotFinishLeavesTheQuestionOpen()
    {
        var ledger = new StorageWriteLedger();
        Assert.True(ledger.Begin());
        ledger.End();

        Assert.True(ledger.Read(new Member(), false).IsDeferred);
        Assert.True(ledger.Begin());
    }

    [Fact]
    public void AMethodHasOneClassificationWhicheverDirectionIsAsked()
    {
        var type = HandBuiltModel.Class("Box");
        var method = new Body(Parameters(1), new Method("Set", type, [], DeclarationFragments.Public));
        method.Writes(method.Scope[0]);
        var accessor = new Body(Parameters(1));
        accessor.Writes(accessor.Scope[0]);
        var ledger = new StorageWriteLedger();
        _ = ledger.Begin();
        ledger.Settle(Solve(method, accessor));
        ledger.End();

        Assert.Same(method.Scope[0], Assert.Single(ledger.Read(method.Member, true).Writes!));
        Assert.Empty(ledger.Read(accessor.Member, true).Writes!);
    }

    private StorageWriteSolution Solve(params Body[] bodies)
    {
        var solution = new StorageWriteSolution(signatures);

        foreach(var body in bodies)
        {
            solution.Add(body.Member, false, body);
        }

        solution.Solve();
        return solution;
    }

    private static HashSet<ITypeParameter> Reached(Body start, Body[] bodies)
    {
        var writes = new HashSet<ITypeParameter>();

        foreach(var wanted in start.Scope)
        {
            var seen = new HashSet<ITypeParameter>();
            var pending = new Stack<(Body Body, ITypeParameter Parameter)>([(start, wanted)]);

            while(pending.TryPop(out var at))
            {
                if(!seen.Add(at.Parameter))
                {
                    continue;
                }

                if(at.Body.Direct.Contains(at.Parameter))
                {
                    _ = writes.Add(wanted);
                    break;
                }

                foreach(var (callee, _, passed) in at.Body.Edges)
                {
                    var target = bodies.Single(body => body.Member == callee);

                    foreach(var (from, to) in passed.Where(pair => pair.Value.Contains(at.Parameter)))
                    {
                        pending.Push((target, from));
                    }
                }
            }
        }

        return writes;
    }

    private static ITypeParameter[] Parameters(int count)
    {
        return [.. Enumerable.Range(0, count).Select(i => new TypeParameter($"T{i}", i, new Scope(null), null))];
    }

    private static Dictionary<ITypeParameter, ITypeParameter[]> Identity(Body from, Body to)
    {
        return from.Scope.Zip(to.Scope).ToDictionary(pair => pair.First, pair => new[] { pair.Second });
    }

    private sealed class Member : IStorageWriteMember
    {
    }

    private sealed class Signatures : IStorageWriteSignatures
    {
        public ITypeParameter[] Writes { get; set; } = [];

        public List<(IStorageWriteMember, bool)> Asked { get; } = [];

        public IReadOnlyCollection<ITypeParameter> WritesOf(IStorageWriteMember member, bool isStore)
        {
            Asked.Add((member, isStore));
            return Writes;
        }
    }

    private sealed class Body(ITypeParameter[] scope, IStorageWriteMember? member = null) : IStorageWriteBody
    {
        private readonly List<ITypeParameter> direct = [];

        public IStorageWriteMember Member { get; } = member ?? new Member();

        public ITypeParameter[] Scope { get; } = scope;

        public List<(IStorageWriteMember Callee, bool IsStore, Dictionary<ITypeParameter, ITypeParameter[]> Passed)> Edges { get; } = [];

        public HashSet<ITypeParameter> Taken { get; } = [];

        public HashSet<ITypeParameter> Built { get; } = [];

        public List<(int Call, ITypeParameter Parameter, bool IsConstructed)> Closed { get; } = [];

        public IReadOnlyCollection<ITypeParameter> Direct => direct;

        public IReadOnlyCollection<ITypeParameter> Defaulted => Taken;

        public IReadOnlyCollection<ITypeParameter> Constructed => Built;

        public int CallCount => Edges.Count;

        public void Writes(params ITypeParameter[] parameters)
        {
            direct.AddRange(parameters);
        }

        public void Calls(IStorageWriteMember callee, bool isStore, Dictionary<ITypeParameter, ITypeParameter[]> passed)
        {
            Edges.Add((callee, isStore, passed));
        }

        public bool IsInScope(ITypeParameter parameter)
        {
            return Scope.Contains(parameter);
        }

        public (IStorageWriteMember, bool) CalleeOf(int call)
        {
            return (Edges[call].Callee, Edges[call].IsStore);
        }

        public IReadOnlyCollection<ITypeParameter> Passed(int call, ITypeParameter parameter)
        {
            return Edges[call].Passed[parameter];
        }

        public void TakeDefault(int call, ITypeParameter parameter)
        {
            Closed.Add((call, parameter, false));
            Taken.UnionWith(Passed(call, parameter));
        }

        public void Construct(int call, ITypeParameter parameter)
        {
            Closed.Add((call, parameter, true));
            Built.UnionWith(Passed(call, parameter));
        }
    }
}