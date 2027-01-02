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
    [InlineData(CallArgumentKind.Array, true, false, false, "array:target")]
    [InlineData(CallArgumentKind.Array, true, true, false, "array:none")]
    [InlineData(CallArgumentKind.Array, false, false, false, "array:none")]
    [InlineData(CallArgumentKind.Group, false, false, true, "")]
    [InlineData(CallArgumentKind.Value, false, false, false, "")]
    [InlineData(CallArgumentKind.Tuple, false, false, true, "")]
    [InlineData(CallArgumentKind.Switch, false, false, true, "")]
    [InlineData(CallArgumentKind.Lambda, false, false, true, "error")]
    [InlineData(CallArgumentKind.Contextual, false, false, true, "error")]
    [InlineData(CallArgumentKind.Tuple, true, false, false, "enter")]
    [InlineData(CallArgumentKind.Tuple, true, true, false, "")]
    [InlineData(CallArgumentKind.Tuple, true, false, true, "tuple enter")]
    [InlineData(CallArgumentKind.Tuple, true, true, true, "tuple")]
    [InlineData(CallArgumentKind.Switch, true, false, false, "enter")]
    [InlineData(CallArgumentKind.Switch, true, true, false, "")]
    [InlineData(CallArgumentKind.Contextual, true, false, true, "contextual")]
    public void EachShapeUsesOnlyItsAdmittedSettlement(
        CallArgumentKind kind, bool hasSlot, bool isRef, bool deferred, string expected)
    {
        var value = new Value(kind, deferred);
        var site = new Site([value]) { Slots = hasSlot ? 1 : 0, Ref = isRef, Failed = true };

        CallSettlement.Settle(site);

        Assert.Equal(expected.Length == 0 ? ["keep", "lend", "groups"] : expected.Split(' ').Concat(["keep", "lend", "groups"]), site.Events);
        Assert.Same(expected.Length == 0 ? value : site.Bound, Assert.Single(site.Kept));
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
        var site = new Site([new Value(CallArgumentKind.Lambda, true)])
        {
            Slots = 1,
            Failed = failed,
            TargetShape = shape ? signature : null,
            HasPriorFailure = priorFailure,
        };

        CallSettlement.Settle(site);

        Assert.Equal([expected, "keep", "lend", "groups"], site.Events);
        Assert.Same(site.Bound, Assert.Single(site.Kept));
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
        var site = new Site([new Value(CallArgumentKind.Lambda, true)])
        {
            Slots = 1,
            Bound = new Value(CallArgumentKind.Value, false, async),
            TargetShape = new FunctionType([], Result),
            DeclaredShape = declaredShape ? new FunctionType([], typeParameter ? Declared : Result) : null,
        };

        CallSettlement.Settle(site);

        Assert.Equal(expected, site.Inferred);
        Assert.Equal(expected ? ["lambda", "infer", "keep", "lend", "groups"] : ["lambda", "keep", "lend", "groups"], site.Events);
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
        var site = new Site(values) { Slots = 4 };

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

    private sealed class Site(IReadOnlyList<Value> values) : ICallSettlement
    {
        public int Count => values.Count;
        public int Slots { get; init; }
        public bool Ref { get; init; }
        public bool Failed { get; init; }
        public bool HasPriorFailure { get; init; }
        public IFunctionType? TargetShape { get; init; }
        public IFunctionType? DeclaredShape { get; init; }
        public Value Bound { get; init; } = new(CallArgumentKind.Value, false);
        public List<string> Events { get; } = [];
        public List<IFailureValue> Kept { get; } = [];
        public List<Value> Read { get; } = [];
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
            return Ref;
        }

        bool ICallSettlement.Failed(int index)
        {
            return Failed;
        }

        public IMistType Target(int index)
        {
            return CallSettlementTests.Target;
        }

        public IMistType Declared(int index)
        {
            return CallSettlementTests.Declared;
        }

        public IFunctionType? Shape(IMistType target)
        {
            return ReferenceEquals(target, CallSettlementTests.Target) ? TargetShape : DeclaredShape;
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