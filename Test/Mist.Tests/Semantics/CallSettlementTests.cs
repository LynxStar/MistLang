using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class CallSettlementTests
{
    private static readonly IMistType Target = HandBuiltModel.Class("Target");
    private static readonly IMistType Declared = HandBuiltModel.Class("Declared");
    private static readonly IMistType Result = HandBuiltModel.Class("Result");

    [Theory]
    [InlineData(0, CallArgumentKind.Array, true, false, false, "array:target")]
    [InlineData(0, CallArgumentKind.Array, true, true, false, "array:none")]
    [InlineData(0, CallArgumentKind.Array, false, false, false, "array:none")]
    [InlineData(0, CallArgumentKind.Group, false, false, true, "")]
    [InlineData(0, CallArgumentKind.Value, false, false, false, "")]
    [InlineData(0, CallArgumentKind.Tuple, false, false, true, "")]
    [InlineData(0, CallArgumentKind.Switch, false, false, true, "")]
    [InlineData(0, CallArgumentKind.Lambda, false, false, true, "error")]
    [InlineData(0, CallArgumentKind.Contextual, false, false, true, "error")]
    [InlineData(0, CallArgumentKind.Tuple, true, false, false, "enter")]
    [InlineData(0, CallArgumentKind.Tuple, true, true, false, "")]
    [InlineData(0, CallArgumentKind.Tuple, true, false, true, "tuple enter")]
    [InlineData(0, CallArgumentKind.Tuple, true, true, true, "tuple")]
    [InlineData(0, CallArgumentKind.Switch, true, false, false, "enter")]
    [InlineData(0, CallArgumentKind.Switch, true, true, false, "")]
    [InlineData(0, CallArgumentKind.Contextual, true, false, true, "contextual")]
    [InlineData(1, CallArgumentKind.Array, true, false, false, "array:target")]
    [InlineData(1, CallArgumentKind.Array, true, true, false, "array:none")]
    [InlineData(1, CallArgumentKind.Tuple, true, false, true, "tuple enter")]
    [InlineData(1, CallArgumentKind.Tuple, true, true, true, "tuple")]
    [InlineData(1, CallArgumentKind.Switch, true, false, false, "enter")]
    [InlineData(1, CallArgumentKind.Switch, true, true, false, "")]
    [InlineData(1, CallArgumentKind.Contextual, true, false, true, "contextual")]
    public void EachShapeUsesOnlyItsAdmittedSettlement(
        int index, CallArgumentKind kind, bool hasSlot, bool isRef, bool deferred, string expected)
    {
        var value = new Value(kind, deferred);
        var prefix = new Value(CallArgumentKind.Value, false);
        var slots = new List<Slot>();
        if(index > 0)
        {
            slots.Add(new(Declared, Result, !isRef));
        }

        if(hasSlot)
        {
            slots.Add(new(Target, Declared, isRef, true));
        }

        var site = new Site(index == 0 ? [value] : [prefix, value])
        {
            SlotData = slots,
        };

        CallSettlement.Settle(site);

        var settlement = expected.Length == 0 ? [] : expected.Split(' ');
        Assert.Equal(Enumerable.Repeat("keep", index).Concat(settlement).Concat(["keep", "lend", "groups"]), site.Events);
        Assert.Equal(index + 1, site.Kept.Count);
        Assert.Same(expected.Length == 0 ? value : site.Bound, site.Kept[index]);
        if(index > 0)
        {
            Assert.Same(prefix, site.Kept[0]);
        }

        if(kind == CallArgumentKind.Array)
        {
            Assert.Same(expected == "array:target" ? Target : null, site.TargetGiven);
        }

        if(expected.Contains("enter", StringComparison.Ordinal))
        {
            Assert.Same(kind == CallArgumentKind.Tuple && deferred ? site.Bound : value, site.Entered);
            Assert.Same(Target, site.TargetGiven);
        }

        if(expected.Contains("tuple", StringComparison.Ordinal) || expected == "contextual")
        {
            Assert.True(site.FailedGiven);
            Assert.Same(Target, site.TargetGiven);
        }
    }

    [Theory]
    [InlineData(false, true, true, false, "parameters")]
    [InlineData(true, true, true, false, "lambda")]
    [InlineData(false, false, true, false, "lambda")]
    [InlineData(false, true, false, false, "lambda")]
    [InlineData(false, true, true, true, "lambda")]
    public void PartialParametersRequireTheExactFallbackConditions(
        bool failed, bool shape, bool errorReturn, bool priorFailure, string expected)
    {
        var signature = new FunctionType([Target], errorReturn ? ErrorType.Instance : Result);
        var prefix = new Value(CallArgumentKind.Value, false);
        var site = new Site([prefix, new Value(CallArgumentKind.Lambda, true)])
        {
            SlotData = [new(Declared, Result, Failed: !failed), new(Target, Declared, Failed: failed)],
            TargetShape = shape ? signature : null,
            HasPriorFailure = priorFailure,
        };

        CallSettlement.Settle(site);

        Assert.Equal(["keep", expected, "keep", "lend", "groups"], site.Events);
        Assert.Equal(2, site.Kept.Count);
        Assert.Same(prefix, site.Kept[0]);
        Assert.Same(site.Bound, site.Kept[1]);
        if(expected == "parameters")
        {
            Assert.Same(signature.ParameterTypes, site.ParametersGiven);
        }
        else
        {
            Assert.Equal(failed, site.FailedGiven);
            Assert.Same(Target, site.TargetGiven);
        }

        Assert.Equal(!failed && shape && errorReturn ? 1 : 0, site.PriorFailureQueries);
    }

    [Theory]
    [InlineData(true, true, true, true)]
    [InlineData(false, true, true, false)]
    [InlineData(true, false, true, false)]
    [InlineData(true, true, false, false)]
    public void AsyncResultInferenceReadsTheDeclaredReturn(
        bool async, bool declaredShape, bool typeParameter, bool expected)
    {
        var site = new Site([new Value(CallArgumentKind.Value, false), new Value(CallArgumentKind.Lambda, true)])
        {
            SlotData = [new(Declared, Result), new(Target, Declared)],
            Bound = new Value(CallArgumentKind.Value, false, async),
            TargetShape = new FunctionType([], Result),
            DeclaredShape = declaredShape ? new FunctionType([], typeParameter ? Declared : Result) : null,
        };

        CallSettlement.Settle(site);

        Assert.Equal(expected, site.Inferred);
        Assert.Same(Target, site.TargetGiven);
        Assert.False(site.FailedGiven);
        Assert.Equal(expected ? ["keep", "lambda", "infer", "keep", "lend", "groups"] : ["keep", "lambda", "keep", "lend", "groups"], site.Events);
    }

    [Fact]
    public void ArgumentsSettleInOrderBeforeSpreadsAndGroups()
    {
        var values = new[]
        {
            new Value(CallArgumentKind.Array, false),
            new Value(CallArgumentKind.Contextual, true),
            new Value(CallArgumentKind.Group, true),
            new Value(CallArgumentKind.Lambda, true),
        };
        var site = new Site(values)
        {
            SlotData = [new(Target, Declared), new(Target, Declared), new(Target, Declared), new(Target, Declared)],
        };

        CallSettlement.Settle(site);

        Assert.Equal(["array:target", "keep", "contextual", "keep", "keep", "lambda", "keep", "lend", "groups"], site.Events);
        Assert.Same(values[2], site.Kept[2]);
        Assert.Equal(values, site.Read);
    }

    private sealed class Value(CallArgumentKind kind, bool deferred, bool async = false) : IFailureValue
    {
        public IMistType Type => Target;
        public CallArgumentKind Kind => kind;
        public bool Deferred => deferred;
        public bool Async => async;
    }

    private sealed record Slot(IMistType Target, IMistType Declared, bool Ref = false, bool Failed = false);

    private sealed class Site(IReadOnlyList<Value> values) : ICallSettlement
    {
        public int Count => values.Count;
        public int Slots => SlotData.Count;
        public IReadOnlyList<Slot> SlotData { get; init; } = [];
        public bool HasPriorFailure { get; init; }
        public IFunctionType? TargetShape { get; init; }
        public IFunctionType? DeclaredShape { get; init; }
        public Value Bound { get; init; } = new(CallArgumentKind.Value, false);
        public List<string> Events { get; } = [];
        public List<IFailureValue> Kept { get; } = [];
        public List<Value> Read { get; } = [];
        public IFailureValue? Entered { get; private set; }
        public bool FailedGiven { get; private set; }
        public IMistType? TargetGiven { get; private set; }
        public IReadOnlyList<IMistType>? ParametersGiven { get; private set; }
        public int PriorFailureQueries { get; private set; }
        public bool Inferred { get; private set; }

        public IFailureValue Argument(int index)
        {
            Read.Add(values[index]);
            return values[index];
        }

        public CallArgumentKind Kind(IFailureValue value)
        {
            return ((Value)value).Kind;
        }

        public bool Deferred(IFailureValue value)
        {
            return ((Value)value).Deferred;
        }

        public bool IsRef(int index)
        {
            return SlotData[index].Ref;
        }

        bool ICallSettlement.Failed(int index)
        {
            return SlotData[index].Failed;
        }

        public IMistType Target(int index)
        {
            return SlotData[index].Target;
        }

        public IMistType Declared(int index)
        {
            return SlotData[index].Declared;
        }

        public IFunctionType? Shape(IMistType target)
        {
            return ReferenceEquals(target, CallSettlementTests.Target)
                ? TargetShape
                : ReferenceEquals(target, CallSettlementTests.Declared) ? DeclaredShape : null;
        }

        public bool IsError(IMistType entity)
        {
            return ReferenceEquals(entity, ErrorType.Instance);
        }

        public bool IsTypeParameter(IMistType entity)
        {
            return ReferenceEquals(entity, CallSettlementTests.Declared);
        }

        public bool PriorFailure()
        {
            PriorFailureQueries++;
            return HasPriorFailure;
        }

        public bool IsAsync(IFailureValue value)
        {
            return ((Value)value).Async;
        }

        public IFailureValue Array(IFailureValue value, IMistType? target)
        {
            Events.Add(target is null ? "array:none" : "array:target");
            TargetGiven = target;
            return Bound;
        }

        public IFailureValue Error(IFailureValue value)
        {
            Events.Add("error");
            return Bound;
        }

        public IFailureValue Tuple(IFailureValue value, IMistType target, bool failed)
        {
            Events.Add("tuple");
            TargetGiven = target;
            FailedGiven = failed;
            return Bound;
        }

        public IFailureValue Enter(IFailureValue value, IMistType target)
        {
            Events.Add("enter");
            Entered = value;
            TargetGiven = target;
            return Bound;
        }

        public IFailureValue Contextual(IFailureValue value, IMistType target, bool failed)
        {
            Events.Add("contextual");
            TargetGiven = target;
            FailedGiven = failed;
            return Bound;
        }

        public IFailureValue Lambda(IFailureValue value, IMistType target, bool failed)
        {
            Events.Add("lambda");
            TargetGiven = target;
            FailedGiven = failed;
            return Bound;
        }

        public IFailureValue Parameters(IFailureValue value, IReadOnlyList<IMistType> parameters)
        {
            Events.Add("parameters");
            ParametersGiven = parameters;
            return Bound;
        }

        public void InferResult(IFailureValue value)
        {
            Assert.Same(Bound, value);
            Events.Add("infer");
            Inferred = true;
        }

        public void Keep(IFailureValue value)
        {
            Events.Add("keep");
            Kept.Add(value);
        }

        public void Lend()
        {
            Events.Add("lend");
        }

        public void Groups()
        {
            Events.Add("groups");
        }
    }
}