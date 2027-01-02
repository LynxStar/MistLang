using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class FunctionInvocationDecisionTests
{
    private static readonly ClassType First = HandBuiltModel.Class("First");
    private static readonly ClassType Second = HandBuiltModel.Class("Second");
    private static readonly ClassType Result = HandBuiltModel.Class("Result");
    private static readonly ClassType Declared = HandBuiltModel.Class("Declared");
    private static readonly ClassType Present = HandBuiltModel.Class("Present");
    private static readonly ClassType Error = HandBuiltModel.Class("Error");
    private static readonly FunctionType Function = new([First, Second], Result);

    [Theory]
    [InlineData("", "shape:Declared bind:First,Second: invoke:Declared convert close:Result task:closed call:closed")]
    [InlineData("conditional", "shape:Present bind:First,Second: invoke:Present convert close:Result task:closed lift:closed call:lifted")]
    [InlineData("conditional task", "shape:Present bind:First,Second: invoke:Present convert close:Result task:closed lift:closed call:lifted drop")]
    [InlineData("unlifted", "shape:Declared bind:First,Second: invoke:Declared convert close:Result task:closed call:closed")]
    [InlineData("task", "shape:Declared bind:First,Second: invoke:Declared convert close:Result task:closed call:closed drop")]
    [InlineData("reported", "shape:Declared bind:First,Second:False,True invoke:Declared convert close:Result task:closed call:closed")]
    [InlineData("short", "shape:Declared bind:First,Second: retain arity:1 failed")]
    [InlineData("reported short", "shape:Declared bind:First,Second:False,True retain arity:1 failed")]
    public void AShapedCalleeTargetsItsArgumentsAndPublishesItsClosedCall(string kind, string events)
    {
        Assert.Equal(events, Bound(new Steps(kind) { Shaped = Function }));
    }

    [Theory]
    [InlineData("", "shape:Declared untargeted retain refuse:Declared failed")]
    [InlineData("placeholder", "shape:Declared untargeted retain open")]
    [InlineData("reported", "shape:Declared untargeted retain open")]
    [InlineData("error", "shape:Error untargeted retain refuse:Error failed")]
    [InlineData("error reported", "shape:Error untargeted:Error:True retain open")]
    [InlineData("type name", "untargeted retain refuse:Declared failed")]
    public void AnUnshapedCalleeBindsItsArgumentsBeforeItIsRefusedOrLeftOpen(string kind, string events)
    {
        Assert.Equal(events, Bound(new Steps(kind)));
    }

    [Fact]
    public void ATypeNameIsNotCalledThroughTheFunctionItNames()
    {
        Assert.Equal("untargeted retain refuse:Declared failed", Bound(new Steps("type name") { Shaped = Function }));
    }

    private static string Bound(Steps steps)
    {
        Assert.Same(FunctionInvocations.Bind(steps, steps, steps), steps.Latest);
        return string.Join(" ", steps.Events);
    }

    private sealed class Value(IMistType type) : IFailureValue
    {
        public IMistType Type => type;
    }

    private sealed class Arguments(int count) : IFunctionArguments
    {
        public int Count => count;
    }

    private sealed class Steps(string kind) : ICallee, ICalleeAccess, ICallabilityQueries, IFunctionInvocationSteps
    {
        private static readonly ClassType Closed = HandBuiltModel.Class("closed");
        private static readonly ClassType LiftedResult = HandBuiltModel.Class("lifted");

        private readonly Method invoke = new("Invoke", Result, [], default);
        private readonly List<IFailureValue> converted = [];
        private Arguments? bound;

        public IFunctionType? Shaped { get; init; }

        public List<string> Events { get; } = [];

        public IFailureValue? Latest { get; private set; }

        public IFailureValue Value { get; } = new Value(kind.Contains("error") ? Error : Declared);

        public string? Name => "value";

        public IMistType? NamedType => kind == "type name" ? First : null;

        public bool IsPlaceholder => kind == "placeholder";

        public bool IsReported => kind.Contains("reported");

        public ICalleeAccess? Access => kind.Contains("conditional") || kind == "unlifted" ? this : null;

        public IFailureValue Receiver => Value;

        public IMistType? NamedReceiver => null;

        public LookupResult? Member => null;

        public bool IsConditional => kind.Contains("conditional");

        public IMistType? PresentType => Present;

        IMistType IFunctionInvocationSteps.Error => Error;

        public IMistType Expand(IMistType subject)
        {
            return subject;
        }

        IMistType ICallabilityQueries.Present(IMistType subject)
        {
            return subject;
        }

        public IFunctionType? Shape(IMistType subject)
        {
            if(bound is null)
            {
                Events.Add($"shape:{subject.Name}");
            }

            return Shaped;
        }

        public bool IsUnsettled(IMistType subject)
        {
            return false;
        }

        public bool AnswersMembers(IMistType subject)
        {
            return true;
        }

        public IMistType TypeValue()
        {
            throw new InvalidOperationException();
        }

        public ExtensionAnswer FindExtensions(IMistType receiver, bool isStatic)
        {
            throw new InvalidOperationException();
        }

        public IReadOnlyList<IMethod>? Methods(LookupResult found)
        {
            throw new InvalidOperationException();
        }

        public IFailureValue Group(ExtensionAnswer answer)
        {
            throw new InvalidOperationException();
        }

        public IReadOnlyList<string> Offering(IMistType receiver, string name, bool isStatic)
        {
            return [];
        }

        public bool HoldsError(IMistType slot)
        {
            return ReferenceEquals(slot, Second);
        }

        public IFunctionArguments BindUntargeted(TypeResolution? fallback)
        {
            Events.Add(fallback is { } told ? $"untargeted:{told.Type.Name}:{told.IsFailed}" : "untargeted");
            return bound = new Arguments(1);
        }

        public IFunctionArguments BindTargeted(IReadOnlyList<IMistType> targets, IReadOnlyList<bool>? failures)
        {
            Events.Add($"bind:{string.Join(",", targets.Select(target => target.Name))}:{string.Join(",", failures ?? [])}");
            return bound = new Arguments(kind.Contains("short") ? 1 : targets.Count);
        }

        public IFailureValue Retain(IFunctionArguments arguments, Func<IFailureValue> bind)
        {
            Assert.Same(bound, arguments);
            Events.Add("retain");
            return bind();
        }

        public void Refuse(CallRefusal refusal)
        {
            Events.Add($"refuse:{refusal.Type.Name}");
        }

        public void RefuseArity(IFunctionType function, int count)
        {
            Assert.Same(Shaped, function);
            Events.Add($"arity:{count}");
        }

        public IFailureValue Failed(IFunctionArguments arguments)
        {
            return Next("failed", arguments);
        }

        public IFailureValue Open(IFunctionArguments arguments)
        {
            return Next("open", arguments);
        }

        public IMethod? InvokeOf(IMistType called)
        {
            Events.Add($"invoke:{called.Name}");
            return invoke;
        }

        public IReadOnlyList<IFailureValue> Convert(IFunctionArguments arguments, IMethod? signature, IReadOnlyList<IMistType> targets)
        {
            Assert.Same(bound, arguments);
            Assert.Same(invoke, signature);
            Assert.Same(Shaped!.ParameterTypes, targets);
            Events.Add("convert");
            return converted;
        }

        public IMistType CloseResult(IMethod? signature, IMistType declared)
        {
            Assert.Same(invoke, signature);
            Events.Add($"close:{declared.Name}");
            return Closed;
        }

        public bool IsTask(IMistType result)
        {
            Events.Add($"task:{result.Name}");
            return kind.Contains("task");
        }

        public IMistType Lift(IMistType result)
        {
            Events.Add($"lift:{result.Name}");
            return LiftedResult;
        }

        public IFailureValue Invoke(
            IFunctionArguments arguments, IReadOnlyList<IFailureValue> values, IMistType result, IReadOnlyList<IMistType> targets, IMethod? signature)
        {
            Assert.Same(converted, values);
            Assert.Same(Shaped!.ParameterTypes, targets);
            Assert.Same(invoke, signature);
            return Next($"call:{result.Name}", arguments);
        }

        public IFailureValue AutoDrop(IFailureValue invocation)
        {
            Assert.Same(Latest, invocation);
            return Next("drop", bound!);
        }

        private Value Next(string step, IFunctionArguments arguments)
        {
            Assert.Same(bound, arguments);
            Events.Add(step);
            var next = new Value(Result);
            Latest = next;
            return next;
        }
    }
}