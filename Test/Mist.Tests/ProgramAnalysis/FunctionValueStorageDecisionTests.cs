using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.CloneFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class FunctionValueStorageDecisionTests
{
    private readonly CloneFragments f = new();
    private readonly FunctionType callable;

    public FunctionValueStorageDecisionTests()
    {
        callable = new FunctionType([], f.Int);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(0, 1)]
    [InlineData(1, 0)]
    [InlineData(1, 1)]
    public void ANestedElementWriteReplacesOnlyThatElement(int outer, int inner)
    {
        string[] targets = ["A", "B", "C", "D"];
        targets[inner + (outer == 0 ? 0 : 2)] = "New";
        for(var read = 0; read < targets.Length; read++)
        {
            var value = Tuple(Tuple(Group("A"), Group("B")), Tuple(Group("C"), Group("D")));
            var pairs = new LocalVariable("pairs", value.Type);
            var seen = Observe(
                Declare(pairs, value),
                Write(Item(Item(Ref(pairs), outer), inner), Group("New")),
                Invoke(Item(Item(Ref(pairs), read / 2), read % 2)));

            AssertSeen([targets[read]], seen.Invoked);
            Assert.Empty(seen.Escaped);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ASwapExchangesTheCallablesOfItsLocations(bool throughElement)
    {
        foreach(var readsLeft in new[] { true, false })
        {
            var left = Local("left");
            Expression value = throughElement ? Tuple(Group("Other"), Group("B")) : Group("B");
            var holder = new LocalVariable("holder", value.Type);
            var seen = Observe(
                Declare(left, Group("A")),
                Declare(holder, value),
                Run(new SwapExpression(HandBuiltModel.Node(), Ref(left), place(), f.Int)),
                Invoke(readsLeft ? Ref(left) : place()));

            AssertSeen([readsLeft ? "B" : "A"], seen.Invoked);

            Expression place()
            {
                return throughElement ? Item(Ref(holder), 1) : Ref(holder);
            }
        }
    }

    [Theory]
    [InlineData(true, "A")]
    [InlineData(false, "B")]
    public void AReplaceYieldsTheOldCallableAndStoresTheNew(bool invokesResult, string expected)
    {
        var slot = Local("slot");
        var old = Local("old");
        var seen = Observe(
            Declare(slot, Group("A")),
            Declare(old, new ReplaceExpression(HandBuiltModel.Node(), Ref(slot), Group("B"), callable)),
            Invoke(Ref(invokesResult ? old : slot)));

        AssertSeen([expected], seen.Invoked);
    }

    [Theory]
    [InlineData(0, "C")]
    [InlineData(1, "A")]
    [InlineData(2, "B")]
    public void ATupleTargetAssignsEachElementFromTheOldValues(int read, string expected)
    {
        LocalVariable[] locals = [Local("first"), Local("second"), Local("third")];
        var target = Tuple(Tuple(Ref(locals[0]), Ref(locals[1])), Ref(locals[2]));
        var value = Tuple(Tuple(Ref(locals[2]), Ref(locals[0])), Ref(locals[1]));
        var seen = Observe(
            Declare(locals[0], Group("A")),
            Declare(locals[1], Group("B")),
            Declare(locals[2], Group("C")),
            Write(target, value),
            Invoke(Ref(locals[read])));

        AssertSeen([expected], seen.Invoked);
    }

    [Theory]
    [InlineData(OutsideStore.Assignment)]
    [InlineData(OutsideStore.Swap)]
    [InlineData(OutsideStore.Replace)]
    [InlineData(OutsideStore.RefArgument)]
    [InlineData(OutsideStore.UnknownRefCaller)]
    [InlineData(OutsideStore.UnknownRefCallerElement)]
    public void AStoreOutsideTrackedLocationsLetsTheCallableEscape(OutsideStore store)
    {
        var field = new Field("Action", callable, OwnershipKind.Unrestricted, Public) { DeclaringType = f.Probe };
        var place = new MemberAccessExpression(HandBuiltModel.Node(), Ref(new LocalVariable("probe", f.Probe)), field.Name, callable,
            member: new FieldResult(field, f.Probe, []));
        var local = Local("local");
        var target = new LocalVariable("target", callable) { IsRef = true };
        var set = Function("Set", Write(Ref(target), Group("A")));
        var pair = new LocalVariable("pair", new TupleType([callable, callable])) { IsRef = true };
        var setElement = Function("SetElement", Write(Item(Ref(pair), 0), Group("A")));
        Statement[] statements = store switch
        {
            OutsideStore.Assignment => [Write(place, Group("A"))],
            OutsideStore.Swap => [Declare(local, Group("A")), Run(new SwapExpression(HandBuiltModel.Node(), Ref(local), place, f.Int))],
            OutsideStore.Replace => [Run(new ReplaceExpression(HandBuiltModel.Node(), place, Group("A"), callable))],
            OutsideStore.RefArgument => [new LocalFunctionStatement(set, [target]), Run(Call(set, null, 0, place))],
            OutsideStore.UnknownRefCaller => [new LocalFunctionStatement(set, [target]), LetEscape(Reference(set))],
            _ => [new LocalFunctionStatement(setElement, [pair]), LetEscape(Reference(setElement))],
        };

        Assert.Contains("A", Observe(statements).Escaped);
    }

    [Theory]
    [InlineData(true, "A")]
    [InlineData(false, "B")]
    public void AWriteThroughAnUncertainAliasKeepsEachPossibleTarget(bool readsFirst, string original)
    {
        var first = Local("first");
        var second = Local("second");
        var alias = new LocalVariable("alias", callable) { IsRef = true };
        var rebind = new RefRebindStatement(HandBuiltModel.Node(), Ref(alias), Ref(second));
        var seen = Observe(
            Declare(first, Group("A")),
            Declare(second, Group("B")),
            Declare(alias, Ref(first)),
            new IfStatement(Ref(Flag()), HandBuiltModel.Block(rebind), null),
            Write(Ref(alias), Group("New")),
            Invoke(Ref(readsFirst ? first : second)));

        AssertSeen([original, "New"], seen.Invoked);
    }

    [Theory]
    [InlineData(0, "A")]
    [InlineData(1, "B")]
    public void AnElementReadSeesThroughAnOptionalReceiver(int index, string expected)
    {
        var tuple = new TupleType([callable, callable]);
        var optional = f.Model.Interner.GetOrCreateUnionType([tuple, new StructType("Void", "Standard", null, null, null)]);
        var pair = new LocalVariable("pair", optional);
        var field = tuple.PositionalFields[index];
        var read = new MemberAccessExpression(HandBuiltModel.Node(), Ref(pair), field.Name, callable, isConditional: true,
            member: new FieldResult(field, tuple, []));
        var action = Local("action");
        var seen = Observe(Declare(pair, Tuple(Group("A"), Group("B"))), Declare(action, read), Invoke(Ref(action)));

        AssertSeen([expected], seen.Invoked);
        Assert.Empty(seen.Escaped);
    }

    [Fact]
    public void AnElementNeverWrittenStaysAnUnknownCallable()
    {
        var consumer = new FunctionType([callable], f.Int);
        var type = new TupleType([callable, consumer]);
        var pair = new LocalVariable("pair", type);
        var call = new InvocationExpression(HandBuiltModel.Node(), Item(Ref(pair), 1), [Group("B")], f.Int, method: null, parameterTypes: [callable]);
        var seen = Observe(
            Declare(pair, Ref(new LocalVariable("input", type))),
            Write(Item(Ref(pair), 0), Group("A")),
            Run(call),
            Invoke(Item(Ref(pair), 0)));

        AssertSeen(["A"], seen.Invoked);
        AssertSeen(["B"], seen.Escaped);
    }

    [Theory]
    [InlineData(0, "A")]
    [InlineData(1, "B")]
    public void ADeeplyNestedElementIsNotLost(int index, string expected)
    {
        const int depth = 20;
        var value = Tuple(Group("A"), Group("B"));
        for(var level = 0; level < depth; level++)
        {
            value = Tuple(value);
        }

        var nested = new LocalVariable("nested", value.Type);
        var action = Local("action");
        Expression read = Ref(nested);
        for(var level = 0; level < depth; level++)
        {
            read = Item(read, 0);
        }

        var seen = Observe(Declare(nested, value), Declare(action, Item(read, index)), Invoke(Ref(action)));

        Assert.Contains(expected, seen.Invoked);
    }

    [Theory]
    [InlineData(true, "A")]
    [InlineData(false, "B")]
    public void AReturnedClosureKeepsTheArgumentOfItsOwnCall(bool readsFirst, string expected)
    {
        var (make, declaration) = ClosureFactory();
        var first = Local("first");
        var second = Local("second");
        var seen = Observe(
            declaration,
            Declare(first, Call(make, null, 0, Group("A"))),
            Declare(second, Call(make, null, 0, Group("B"))),
            Invoke(Ref(readsFirst ? first : second)));

        AssertSeen([expected], seen.Invoked);
    }

    [Theory]
    [InlineData(true, "A")]
    [InlineData(false, "B")]
    public void AReenteredCallSiteDoesNotReplaceARetainedClosuresArgument(bool readsFirst, string expected)
    {
        var (make, declaration) = ClosureFactory();
        var input = Local("input");
        var relay = Function("Relay", Return(Call(make, null, 0, Ref(input))));
        var first = Local("first");
        var second = Local("second");
        var seen = Observe(
            declaration,
            new LocalFunctionStatement(relay, [input]),
            Declare(first, Call(relay, null, 0, Group("A"))),
            Declare(second, Call(relay, null, 0, Group("B"))),
            Invoke(Ref(readsFirst ? first : second)));

        Assert.Contains(expected, seen.Invoked);
    }

    [Fact]
    public void AnInnerClosureRetainsTheFrameItsOuterClosureCaptured()
    {
        var input = Local("input");
        var make = Function("Make", Return(Lambda(Lambda(InvocationOf(Ref(input))))));
        var outer = Local("outer");
        var inner = Local("inner");
        var seen = Observe(
            new LocalFunctionStatement(make, [input]),
            Declare(outer, Call(make, null, 0, Group("A"))),
            Declare(inner, InvocationOf(Ref(outer))),
            Write(Ref(outer), Group("Other")),
            Invoke(Ref(inner)));

        AssertSeen(["A"], seen.Invoked);
    }

    [Fact]
    public void AClosureStoredInACallersLocalKeepsItsFrame()
    {
        var input = Local("input");
        var saved = Local("saved");
        var fill = Function("Fill", Write(Ref(saved), Lambda(InvocationOf(Ref(input)))));
        var seen = Observe(
            Declare(saved, Group("Other")),
            new LocalFunctionStatement(fill, [input]),
            Run(Call(fill, null, 0, Group("A"))),
            Invoke(Ref(saved)));

        AssertSeen(["A"], seen.Invoked);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnEscapedClosureObservesWritesAfterACallReturns(bool escapesInsideTheCall)
    {
        var action = Local("action");
        var escape = LetEscape(Lambda(InvocationOf(Ref(action))));
        var helper = escapesInsideTheCall ? Function("Helper", escape) : Function("Helper");
        List<Statement> statements = [Declare(action, Group("Other")), new LocalFunctionStatement(helper, [])];
        if(!escapesInsideTheCall)
        {
            statements.Add(escape);
        }

        statements.AddRange([Run(Call(helper, null, 0)), Write(Ref(action), Group("A"))]);

        AssertSeen(["A", "Other"], Observe([.. statements]).Invoked);
    }

    [Theory]
    [InlineData(true, "A")]
    [InlineData(false)]
    public void AnEscapedClosureKeepsTheArgumentOfAFinishedCall(bool laterInvokes, params string[] expected)
    {
        var action = new LocalVariable("action", new FunctionType([callable], f.Int));
        var input = Local("input");
        var pass = new InvocationExpression(HandBuiltModel.Node(), Ref(action), [Ref(input)], f.Int, method: null, parameterTypes: [callable]);
        var helper = Function("Helper", LetEscape(Lambda(pass)));
        var seen = Observe(
            Declare(action, Consumer(invokes: false)),
            new LocalFunctionStatement(helper, [input]),
            Run(Call(helper, null, 0, Group("A"))),
            Write(Ref(action), Consumer(laterInvokes)));

        AssertSeen(expected, seen.Invoked);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnEscapedClosureObservesAnExchange(bool swaps)
    {
        var slot = Local("slot");
        var other = Local("other");
        Expression exchange = swaps
            ? new SwapExpression(HandBuiltModel.Node(), Ref(slot), Ref(other), f.Int)
            : new ReplaceExpression(HandBuiltModel.Node(), Ref(slot), Ref(other), callable);
        var seen = Observe(
            Declare(slot, Group("Before")),
            Declare(other, Group("A")),
            LetEscape(Lambda(InvocationOf(Ref(slot)))),
            Run(exchange));

        AssertSeen(["A", "Before"], seen.Invoked);
    }

    [Fact]
    public void AReenteredRefParameterKeepsItsEarlierTarget()
    {
        var target = new LocalVariable("target", callable) { IsRef = true };
        var sink = new LocalVariable("sink", new FunctionType([callable], f.Int));
        var local = Local("local");
        var recurse = Function("Recurse");
        recurse.Body!.Statements =
        [
            Declare(local, Group("Other")),
            new IfStatement(Ref(Flag()), HandBuiltModel.Block(
                Run(Call(recurse, null, 0, Ref(local), Consumer(invokes: false))),
                Run(new InvocationExpression(HandBuiltModel.Node(), Ref(sink), [Ref(local)], f.Int, method: null, parameterTypes: [callable])),
                Write(Ref(target), Group("A"))), null),
        ];
        var initial = Local("initial");
        var seen = Observe(
            Declare(initial, Group("Initial")),
            new LocalFunctionStatement(recurse, [target, sink]),
            Run(Call(recurse, null, 0, Ref(initial), Consumer(invokes: true))));

        AssertSeen(["A", "Other"], seen.Invoked);
    }

    [Fact]
    public void AReenteredFramesElementWriteKeepsTheEarlierElement()
    {
        var input = Local("input");
        var pair = new LocalVariable("pair", new TupleType([callable, callable]));
        var recurse = Function("Recurse");
        recurse.Body!.Statements =
        [
            Declare(pair, Tuple(Group("Other"), Group("Sibling"))),
            new IfStatement(Ref(Flag()), HandBuiltModel.Block(
                Write(Item(Ref(pair), 0), Ref(input)),
                Run(Call(recurse, null, 0, Group("A"))),
                Invoke(Item(Ref(pair), 0))),
                HandBuiltModel.Block(Write(Item(Ref(pair), 0), Group("Inner")))),
        ];
        var seen = Observe(new LocalFunctionStatement(recurse, [input]), Run(Call(recurse, null, 0, Group("First"))));

        Assert.Contains("A", seen.Invoked);
        Assert.Contains("First", seen.Invoked);
        Assert.DoesNotContain("Sibling", seen.Invoked);
    }

    [Fact]
    public void AnOperandEvaluatedBeforeACallKeepsItsCallable()
    {
        var action = Local("action");
        var pair = new LocalVariable("pair", new TupleType([callable, f.Int]));
        var overwrite = Function("Overwrite", Write(Ref(action), Group("B")), Return(HandBuiltModel.Literal(f.Int, 0)));
        var seen = Observe(
            Declare(action, Group("A")),
            new LocalFunctionStatement(overwrite, []),
            Declare(pair, Tuple(Ref(action), Call(overwrite, null, 0))),
            Invoke(Item(Ref(pair), 0)));

        AssertSeen(["A"], seen.Invoked);
    }

    [Fact]
    public void AnIndexArgumentFlowsIntoTheGettersParameter()
    {
        var index = new Parameter("index", callable);
        var body = HandBuiltModel.Block(Return(Ref(new LocalVariable(index.Name, callable) { Parameter = index })));
        var indexer = new Indexer(callable, [index], Public)
        {
            DeclaringType = f.Probe,
            Scope = new MemberScope(f.Probe.Scope),
            Getter = new PropertyAccessor { Body = body },
        };
        var read = new IndexExpression(HandBuiltModel.Node(), Ref(new LocalVariable("probe", f.Probe)), Group("A"), callable) { Indexer = indexer };
        var seen = Observe(new FunctionValueUses.GetterTarget(body, TypeSubstitution.Empty, indexer), Invoke(read));

        AssertSeen(["A"], seen.Invoked);
        Assert.Empty(seen.Escaped);
    }

    private (Method Make, Statement Declaration) ClosureFactory()
    {
        var input = Local("input");
        var make = Function("Make", Return(Lambda(InvocationOf(Ref(input)))));
        return (make, new LocalFunctionStatement(make, [input]));
    }

    private static (string[] Invoked, string[] Escaped) Observe(params Statement[] statements)
    {
        return Observe(getter: null, statements);
    }

    private static (string[] Invoked, string[] Escaped) Observe(FunctionValueUses.GetterTarget? getter, params Statement[] statements)
    {
        var root = new SourceRoot(HandBuiltModel.Block(statements), null, MistAssembly.Synthetic, null);
        var found = FunctionValueUses.FindReachability(new FlowGraphs(), [root], Array.Empty<SourceRoot>().ToLookup(body => body.Root),
            (_, method, closing) => [new FunctionValueUses.Target(method, closing)],
            (_, _) => getter is null ? [] : [getter], new HashSet<object>(), includeEscapes: true);
        return (Names(found.Invoked), Names(found.Escaped));
    }

    private static string[] Names(IEnumerable<(FunctionReferenceExpression Group, TypeSubstitution Closing)> uses)
    {
        return [.. uses.Select(use => use.Group.Method.Name).Distinct().Order(StringComparer.Ordinal)];
    }

    private static void AssertSeen(string[] expected, string[] actual)
    {
        Assert.Equal(expected.Order(StringComparer.Ordinal), actual);
    }

    private Method Function(string name, params Statement[] body)
    {
        return new Method(name, callable, [], Public) { Body = HandBuiltModel.Block(body) };
    }

    private FunctionReferenceExpression Group(string name)
    {
        return new FunctionReferenceExpression(HandBuiltModel.Node(), null, new Method(name, f.Int, [], Public), callable);
    }

    private LambdaExpression Lambda(Expression result)
    {
        return new LambdaExpression(HandBuiltModel.Node(), [], result, null, false, callable);
    }

    private LambdaExpression Consumer(bool invokes)
    {
        var received = Local("received");
        Expression result = invokes ? InvocationOf(Ref(received)) : HandBuiltModel.Literal(f.Int, 0);
        return new LambdaExpression(HandBuiltModel.Node(), [received], result, null, false, new FunctionType([callable], f.Int));
    }

    private FunctionReferenceExpression Reference(Method function)
    {
        return new FunctionReferenceExpression(HandBuiltModel.Node(), null, function, callable);
    }

    private ExpressionStatement LetEscape(Expression value)
    {
        return Run(Call(new Method("Outside", f.Int, [new Parameter("callback", callable)], Public), null, 0, value));
    }

    private InvocationExpression InvocationOf(Expression target)
    {
        return new InvocationExpression(HandBuiltModel.Node(), target, [], callable, method: null, parameterTypes: []);
    }

    private ExpressionStatement Invoke(Expression target)
    {
        return Run(InvocationOf(target));
    }

    private static ExpressionStatement Run(Expression expression)
    {
        return new ExpressionStatement(expression);
    }

    private static ExpressionStatement Write(Expression target, Expression value)
    {
        return Run(new AssignmentExpression(HandBuiltModel.Node(), target, value, target.Type));
    }

    private static LocalDeclarationStatement Declare(LocalVariable local, Expression value)
    {
        return new LocalDeclarationStatement(local, value);
    }

    private static TupleLiteralExpression Tuple(params Expression[] elements)
    {
        return new TupleLiteralExpression(HandBuiltModel.Node(), elements, new string?[elements.Length],
            new TupleType([.. elements.Select(element => element.Type)]));
    }

    private static MemberAccessExpression Item(Expression receiver, int index)
    {
        var tuple = (TupleType)receiver.Type;
        var field = tuple.PositionalFields[index];
        return new MemberAccessExpression(HandBuiltModel.Node(), receiver, field.Name, field.Type, member: new FieldResult(field, tuple, []));
    }

    private LocalVariable Local(string name)
    {
        return new LocalVariable(name, callable);
    }

    private static LocalVariable Flag()
    {
        return new LocalVariable("flag", new StructType("Boolean", "System", null, null, null));
    }

    public enum OutsideStore
    {
        Assignment,
        Swap,
        Replace,
        RefArgument,
        UnknownRefCaller,
        UnknownRefCallerElement,
    }
}