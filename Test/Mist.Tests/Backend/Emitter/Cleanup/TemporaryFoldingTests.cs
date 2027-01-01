using System.Collections.Immutable;
using Mist.Backends.CSharpTranspiler.Emitter.Cleanup;
using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Backends.CSharpTranspiler.Emitter.Storage;
using Mist.ProgramModel.Model.Enums;

namespace Mist.Tests.Backend.Emitter.Cleanup;

[Trait("Tier", "1")]
public sealed class TemporaryFoldingTests
{
    private static readonly CsNamed Integer = new("System", "Int32");
    private static readonly CsNamed Truth = new("System", "Boolean");
    private static readonly CsNamed Owner = new("Example", "Container");

    private readonly CsVariable x = new(new CsLocal("x", Integer, false));
    private readonly CsVariable y = new(new CsLocal("y", Integer, false));
    private readonly CsVariable saved = new(new CsLocal("t", Integer, true));
    private readonly CsLiteral one = new(1, Integer);

    private static CsCall Call(string name, params CsExpression[] inputs)
    {
        return new CsCall(new CsMember(new CsTypeName(Owner), name), [.. inputs]);
    }

    private static ImmutableArray<CsStatement> Clean(params CsStatement[] steps)
    {
        var signature = new CsSignature(Owner, "Run", Integer, true, []);
        var method = new CsMethod(Accessibility.Public, signature, [], null, new CsBlock([.. steps]));
        return TreeCleanup.Clean(method).Body.Statements;
    }

    [Fact]
    public void AReadCrossesAnUnrelatedStoreAndPlainDeclarations()
    {
        var other = new CsLocal("other", Integer, false);
        var steps = Clean(new CsDeclarationStatement(saved.Local, x), new CsDeclarationStatement(other, y),
            new CsAssign(y, one), new CsReturn(saved));

        Assert.Equal(3, steps.Length);
        Assert.Equal(new CsReturn(x), steps[^1]);
    }

    [Fact]
    public void ACopyOfTheReceiverNestsAheadOfALaterCall()
    {
        var copy = new CsVariable(new CsLocal("t", Owner, true) { Storage = Held.ByValue });
        var steps = Clean(new CsDeclarationStatement(copy.Local, new CsThis()), new CsReturn(Call("Join", copy, Call("Bump"))));

        Assert.True(steps is [CsReturn { Value: CsCall { Arguments: [CsThis, CsCall { Target: CsMember { Name: "Bump" } }] } }]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ACopyOfTheReceiverStaysBehindAStoreToItsFieldAndBehindAnEarlierCall(bool store)
    {
        var copy = new CsVariable(new CsLocal("t", Owner, true) { Storage = Held.ByValue });
        var declared = new CsDeclarationStatement(copy.Local, new CsThis());
        var steps = store
            ? Clean(declared, new CsAssign(new CsMember(new CsThis(), "Count"), one), new CsReturn(copy))
            : Clean(declared, new CsEvaluate(Call("Bump")), new CsReturn(copy));

        Assert.Equal(declared, steps[0]);
        Assert.Equal(new CsReturn(copy), steps[^1]);
    }

    [Fact]
    public void AReadStopsAtAStoreToItsSourceEvenWithAnotherReadAfterwards()
    {
        var steps = Clean(new CsDeclarationStatement(saved.Local, x), new CsAssign(x, one), new CsReturn(Call("Pair", saved, x)));

        Assert.True(steps is [CsDeclarationStatement, CsAssign, CsReturn { Value: CsCall { Arguments: [CsVariable earlier, CsVariable later] } }]
            && earlier == saved && later == x);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DifferentLocalNamesDoNotProveReferenceStorageDisjoint(bool readThroughReference)
    {
        var alias = new CsVariable(new CsLocal("alias", Integer, false) { Passing = ArgumentPassing.Reference });
        var steps = Clean(new CsDeclarationStatement(saved.Local, readThroughReference ? alias : x),
            new CsAssign(readThroughReference ? x : alias, one), new CsReturn(saved));

        Assert.Equal(new CsReturn(saved), steps[^1]);
    }

    [Fact]
    public void ReferenceArgumentsKeepThePlaceAndTheEarlierSnapshot()
    {
        var change = Call("Change", new CsReference(x, ArgumentPassing.Reference));
        var steps = Clean(new CsDeclarationStatement(saved.Local, x), new CsEvaluate(change), new CsReturn(saved));

        Assert.Equal(new CsReturn(saved), steps[^1]);
        var address = new CsReference(saved, ArgumentPassing.ReadonlyReference);
        var passed = Clean(new CsDeclarationStatement(saved.Local, x), new CsReturn(Call("Read", address)));
        Assert.True(passed is [CsDeclarationStatement, CsReturn { Value: CsCall { Arguments: [CsReference reference] } }] && reference == address);
    }

    [Fact]
    public void AFunctionMayWriteItsCapture()
    {
        var function = new CsLocal("change", new CsNamed("System", "Action"), false);
        var lambda = new CsLambda([], new CsBlock([new CsAssign(x, one)]), false);
        var steps = Clean(new CsDeclarationStatement(function, lambda), new CsDeclarationStatement(saved.Local, x),
            new CsEvaluate(new CsCall(new CsVariable(function), [])), new CsReturn(saved));

        Assert.Equal(new CsReturn(saved), steps[^1]);
    }

    [Fact]
    public void EarlierReadsMayNestWhenTheCallNestsBetweenThem()
    {
        var result = new CsVariable(new CsLocal("result", Integer, true));
        var later = new CsVariable(new CsLocal("later", Integer, true));
        var steps = Clean(new CsDeclarationStatement(saved.Local, x), new CsDeclarationStatement(result.Local, Call("Change")),
            new CsDeclarationStatement(later.Local, x), new CsReturn(Call("Combine", saved, result, later)));

        Assert.True(steps is [CsReturn { Value: CsCall { Arguments: [CsVariable first, CsCall { Target: CsMember { Name: "Change" } }, CsVariable last] } }]
            && first == x && last == x);
    }

    [Fact]
    public void AReversedArgumentListCannotReverseTwoCalls()
    {
        var second = new CsVariable(new CsLocal("second", Integer, true));
        var steps = Clean(new CsDeclarationStatement(saved.Local, Call("First")), new CsDeclarationStatement(second.Local, Call("Second")),
            new CsReturn(Call("Pair", second, saved)));

        Assert.True(steps is [CsDeclarationStatement { Initial: CsCall { Target: CsMember { Name: "First" } } },
            CsReturn { Value: CsCall { Arguments: [CsCall { Target: CsMember { Name: "Second" } }, CsVariable last] } }] && last == saved);
    }

    [Fact]
    public void ACallCannotMovePastAnEarlierLiveReadInTheConsumer()
    {
        var steps = Clean(new CsDeclarationStatement(saved.Local, Call("Change")), new CsReturn(Call("Pair", x, saved)));

        Assert.Equal(2, steps.Length);
    }

    [Fact]
    public void AReadCannotMovePastAnEarlierComputationInTheConsumer()
    {
        var steps = Clean(new CsDeclarationStatement(saved.Local, x), new CsReturn(new CsBinary(CsBinaryKind.Add, Call("Change"), saved)));

        Assert.Equal(2, steps.Length);
    }

    [Fact]
    public void AnElementTargetMayFailBeforeTheStore()
    {
        var target = new CsElement(new CsVariable(new CsLocal("array", new CsArray(Integer), false)), x);
        var steps = Clean(new CsDeclarationStatement(saved.Local, Call("First")), new CsAssign(target, saved));

        Assert.True(steps is [CsDeclarationStatement, CsAssign { Value: CsVariable value }] && value == saved);
    }

    [Fact]
    public void AnElementReadFoldsThroughArithmeticIntoTheStore()
    {
        var array = new CsVariable(new CsLocal("array", new CsArray(Integer), false));
        var index = new CsVariable(new CsLocal("index", Integer, true));
        var result = new CsVariable(new CsLocal("result", Integer, true));
        var steps = Clean(new CsDeclarationStatement(index.Local, x), new CsDeclarationStatement(saved.Local, new CsElement(array, index)),
            new CsDeclarationStatement(result.Local, new CsBinary(CsBinaryKind.Add, saved, one)), new CsAssign(y, result));

        Assert.Equal(new CsAssign(y, new CsBinary(CsBinaryKind.Add, new CsElement(array, x), one)), Assert.Single(steps));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AReceiverCanLoseItsCopyOnlyWhenTheCopyHoldsAReference(bool reference)
    {
        var source = new CsVariable(new CsLocal("source", Owner, false));
        var temp = new CsLocal("receiver", Owner, true) { Storage = reference ? Held.ByReference : Held.ByValue };
        var steps = Clean(new CsDeclarationStatement(temp, source), new CsReturn(new CsCall(new CsMember(new CsVariable(temp), "Mutate"), [])));

        Assert.Equal(reference ? 1 : 2, steps.Length);
        var call = Assert.IsType<CsCall>(Assert.IsType<CsReturn>(steps[^1]).Value);
        Assert.Equal(new CsMember(reference ? source : new CsVariable(temp), "Mutate"), call.Target);
    }

    [Fact]
    public void AWaitDoesNotAcquireAnEarlierRead()
    {
        var steps = Clean(new CsDeclarationStatement(saved.Local, x), new CsDeclarationStatement(y.Local, new CsAwait(Call("Change"))), new CsReturn(saved));

        Assert.Equal(new CsReturn(saved), steps[^1]);
    }

    [Fact]
    public void AWaitMayConsumeItsWorkDirectly()
    {
        var pending = new CsVariable(new CsLocal("work", new CsNamed("System.Threading.Tasks", "Task"), true));
        var steps = Clean(new CsDeclarationStatement(pending.Local, Call("Work")), new CsEvaluate(new CsAwait(pending)));

        Assert.True(steps is [CsEvaluate { Value: CsAwait { Work: CsCall { Target: CsMember { Name: "Work" } } } }]);
    }

    [Fact]
    public void ADeferredOrRepeatedUseNeverTakesTheInitializerWithIt()
    {
        var read = new CsDeclarationStatement(saved.Local, Call("Once"));
        var returned = new CsBlock([new CsReturn(saved)]);
        var lambda = new CsLambda([], returned, false);
        var test = new CsBinary(CsBinaryKind.Equal, saved, one);

        _ = Assert.IsType<CsDeclarationStatement>(Clean(read, new CsReturn(lambda))[0]);
        _ = Assert.IsType<CsDeclarationStatement>(Clean(read, new CsWhile(test, new CsBlock([new CsBreak()])))[0]);
        _ = Assert.IsType<CsDeclarationStatement>(Clean(read, new CsIf(test with { Left = x }, returned, null))[0]);
        _ = Assert.IsType<CsDeclarationStatement>(Clean(read, new CsTry(returned, new CsBlock([])))[0]);
        _ = Assert.IsType<CsDeclarationStatement>(Clean(read, new CsCatch(returned, new CsLocal("error", Owner, false), new CsBlock([])))[0]);
    }

    [Fact]
    public void AUseInANestedFunctionCountsEvenWhenAnotherUseIsAdjacent()
    {
        var lambda = new CsLambda([], new CsBlock([new CsReturn(saved)]), false);
        var steps = Clean(new CsDeclarationStatement(saved.Local, x), new CsEvaluate(Call("Observe", saved)), new CsReturn(lambda));

        Assert.Equal(3, steps.Length);
    }

    [Fact]
    public void AConditionAndTwoExclusiveStoresGiveOneLazyValue()
    {
        var flag = new CsVariable(new CsLocal("flag", Truth, true));
        var branch = new CsIf(flag, new CsBlock([new CsAssign(saved, Call("Yes"))]), new CsBlock([new CsAssign(saved, Call("No"))]));
        var steps = Clean(new CsDeclarationStatement(saved.Local, null), new CsDeclarationStatement(flag.Local, Call("Test")), branch, new CsReturn(saved));

        Assert.Equal(new CsReturn(new CsConditional(Call("Test"), Call("Yes"), Call("No"))), Assert.Single(steps));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ShortCircuitStoresKeepTheRightSideConditional(bool conjunction)
    {
        var result = new CsVariable(new CsLocal("result", Truth, true));
        var condition = new CsVariable(new CsLocal("condition", Truth, false));
        var yes = new CsAssign(result, conjunction ? Call("Right") : new CsLiteral(true, Truth));
        var no = new CsAssign(result, conjunction ? new CsLiteral(false, Truth) : Call("Right"));
        var steps = Clean(new CsDeclarationStatement(result.Local, null), new CsIf(condition, new CsBlock([yes]), new CsBlock([no])), new CsReturn(result));

        var kind = conjunction ? CsBinaryKind.AndAlso : CsBinaryKind.OrElse;
        Assert.Equal(new CsReturn(new CsBinary(kind, condition, Call("Right"))), Assert.Single(steps));
    }

    [Fact]
    public void AComputationBeforeABranchCannotSinkIntoOneArm()
    {
        var result = new CsVariable(new CsLocal("result", Integer, true));
        var branch = new CsIf(Call("Test"), new CsBlock([new CsAssign(result, saved)]), new CsBlock([new CsAssign(result, one)]));
        var steps = Clean(new CsDeclarationStatement(saved.Local, Call("Always")), new CsDeclarationStatement(result.Local, null), branch, new CsReturn(result));

        Assert.True(steps is [CsDeclarationStatement { Initial: CsCall { Target: CsMember { Name: "Always" } } },
            CsReturn { Value: CsConditional { Then: CsVariable read } }] && read == saved);
    }

    [Fact]
    public void AddressableStorageAndTypeChangingCopiesStayBound()
    {
        var reference = new CsLocal("alias", Integer, true) { Passing = ArgumentPassing.Reference };
        var stack = new CsLocal("stack", Owner, true) { Storage = Held.OnStackOnly };
        var wider = new CsLocal("wider", new CsNamed("System", "Int64"), true);

        Assert.Equal(2, Clean(new CsDeclarationStatement(reference, x), new CsReturn(new CsVariable(reference))).Length);
        Assert.Equal(2, Clean(new CsDeclarationStatement(stack, Call("Borrow")), new CsReturn(new CsVariable(stack))).Length);
        Assert.Equal(2, Clean(new CsDeclarationStatement(wider, x), new CsReturn(new CsVariable(wider))).Length);
        Assert.Equal(2, Clean(new CsDeclarationStatement(y.Local, x), new CsReturn(y)).Length);
    }

    [Fact]
    public void AConstantCannotTurnRuntimeArithmeticIntoConstantArithmetic()
    {
        var zero = new CsBinary(CsBinaryKind.Subtract, one, one);
        var division = new CsBinary(CsBinaryKind.Divide, one, saved);
        var steps = Clean(new CsDeclarationStatement(saved.Local, zero), new CsReturn(division));

        Assert.Equal(new CsReturn(division), steps[^1]);
    }

    [Fact]
    public void AnOrderedInitializerIsABarrierEvenWhenItsResultIsNeverRead()
    {
        void staysBefore(CsExpression initializer)
        {
            var steps = Clean(new CsDeclarationStatement(saved.Local, Call("First")), new CsDeclarationStatement(y.Local, initializer),
                new CsReturn(saved));
            Assert.Equal(new CsReturn(saved), steps[^1]);
        }

        staysBefore(Call("Other"));
        staysBefore(new CsMember(new CsThis(), "Next"));
        staysBefore(new CsElement(new CsVariable(new CsLocal("array", new CsArray(Integer), false)), x));
        staysBefore(new CsNew(Integer, []));
        staysBefore(new CsBinary(CsBinaryKind.Divide, one, x));
        staysBefore(new CsCast(Integer, x));
    }

    [Fact]
    public void APlainReadCrossesNoCallEvenIfItsResultIsAssignedToAnotherLocal()
    {
        var steps = Clean(new CsDeclarationStatement(saved.Local, x), new CsDeclarationStatement(y.Local, Call("Change")),
            new CsReturn(Call("Pair", saved, y)));

        Assert.True(steps is [CsDeclarationStatement, CsDeclarationStatement, CsReturn { Value: CsCall { Arguments: [CsVariable earlier, _] } }]
            && earlier == saved);
    }

    [Fact]
    public void AnEmptyDeclarationAndFixedArgumentsDoNotBlockANestedComputation()
    {
        var argument = new CsVariable(new CsLocal("arg", Integer, true));
        var steps = Clean(new CsDeclarationStatement(saved.Local, Call("Read")), new CsDeclarationStatement(y.Local, null),
            new CsDeclarationStatement(argument.Local, new CsUnary(CsUnaryKind.Negate, saved)),
            new CsReturn(new CsNew(Owner, [one, new CsDefault(Integer), argument])));

        Assert.True(steps is [CsDeclarationStatement { Initial: null }, CsReturn { Value: CsNew { Arguments: [_, _, CsUnary { Value: CsCall }] } }]);
    }

    [Fact]
    public void TypeTestsAndCastsCanNestWithoutReevaluatingTheirInput()
    {
        var result = new CsVariable(new CsLocal("result", Truth, true));
        var cast = new CsCast(Integer, x);
        var steps = Clean(new CsDeclarationStatement(saved.Local, cast), new CsDeclarationStatement(result.Local, new CsIs(saved, Integer)),
            new CsReturn(new CsUnary(CsUnaryKind.Not, result)));

        Assert.Equal(new CsReturn(new CsUnary(CsUnaryKind.Not, new CsIs(cast, Integer))), Assert.Single(steps));
    }

    [Fact]
    public void AnUnselectedPlaceDoesNotAcquireAnEagerRead()
    {
        var choice = new CsChoose(Call("Test"), saved, y);
        var steps = Clean(new CsDeclarationStatement(saved.Local, Call("Always")), new CsAssign(choice, one));

        Assert.Equal(new CsAssign(choice, one), steps[^1]);
        Assert.Equal(2, steps.Length);
    }

    [Fact]
    public void AWaitResultAllocationOrLambdaKeepsItsBinding()
    {
        static void staysBound(CsType type, CsExpression expression)
        {
            var binding = new CsLocal("result", type, true);
            var steps = Clean(new CsDeclarationStatement(binding, expression), new CsReturn(new CsVariable(binding)));
            Assert.Equal(2, steps.Length);
        }

        staysBound(Integer, new CsAwait(Call("Work")));
        staysBound(new CsArray(Integer), new CsNewArray(Integer, x));
        staysBound(new CsConstructed(new CsNamed("System", "Func"), [Integer]), new CsLambda([], new CsBlock([new CsReturn(x)]), false));
    }
}