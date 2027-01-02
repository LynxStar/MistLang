using System.Reflection;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class TaskDropDecisionTests
{
    private static readonly ClassType Number = new("Int32", "Standard", new Scope(null), null, null);
    private static readonly ConstructedType Held = new(new ClassType("Task<>", "Standard", new Scope(null), null, null), [Number]);
    private static readonly TypeAlias Named = new("Task", "Standard", new Scope(null), null, new TypeAliasDeclarationNode()) { AliasedType = Held };
    private static readonly ClassType OptionalHeld = HandBuiltModel.Class("OptionalTask");
    private static readonly ClassType OptionalNamed = HandBuiltModel.Class("OptionalAlias");

    [Fact]
    public void OnlyTheSelectedAssemblySuppliesTheDropDecisions()
    {
        var target = typeof(TaskDropDecisionTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;
        var compiler = typeof(PostfixBinder).Assembly;
        foreach(var type in new[] { typeof(TaskDropBinding), typeof(ITaskDropSteps) })
        {
            Assert.Equal(target, type.Assembly.GetName().Name);
            Assert.Equal(target == compiler.GetName().Name, compiler.GetType(type.FullName!) is not null);
        }
    }

    [Theory]
    [InlineData("", null, false)]
    [InlineData("async", null, true)]
    [InlineData("conditional async", null, true)]
    [InlineData("conditional", null, false)]
    [InlineData("outside", null, false)]
    [InlineData("conditional outside", null, true)]
    [InlineData("conditional outside lambda", null, false)]
    [InlineData("", "number", false)]
    [InlineData("", "task", true)]
    [InlineData("", "alias", true)]
    [InlineData("", "optional task", false)]
    [InlineData("conditional", "number", false)]
    [InlineData("conditional", "task", true)]
    [InlineData("conditional", "optional task", true)]
    [InlineData("conditional", "optional alias", true)]
    [InlineData("conditional outside lambda", "optional task", true)]
    public void ACallKeepsItsTaskOnlyWhereItsContextOrPositionWantsIt(string context, string? target, bool keeps)
    {
        var steps = new Steps(context, target);
        var call = new Value(Held);

        var result = TaskDropBinding.Insert(call, steps);

        Assert.Same(keeps ? call : steps.Called, result);
        Assert.Equal(keeps ? [] : ["resolve", "call implicit"], steps.Events);
    }

    [Theory]
    [InlineData("task", false)]
    [InlineData("alias", false)]
    [InlineData("optional task", true)]
    [InlineData("optional alias", true)]
    public void DropIsFoundOnThePresentTaskBelowAnyAliasAndCalledOnTheValueItself(string held, bool isConditional)
    {
        var steps = new Steps("", null);
        var task = new Value(Typed(held)!);

        Assert.Same(steps.Called, TaskDropBinding.Bind(task, false, steps));

        Assert.Equal(["resolve", "call written"], steps.Events);
        Assert.Same(Held, steps.Owner);
        Assert.Same(task, steps.Receiver);
        Assert.Same(isConditional ? steps.OptionalInner(task.Type) : null, steps.Present);
        Assert.Same(steps.Answer.Found, steps.Given.Found);
    }

    [Fact]
    public void ATypeWithoutDropIsAnErrorAndNoCall()
    {
        var steps = new Steps("", null) { Lacks = true };

        Assert.Same(steps.Absent, TaskDropBinding.Bind(new Value(Number), true, steps));
        Assert.Equal(["resolve", "missing"], steps.Events);
    }

    private static IMistType? Typed(string? name)
    {
        return name switch
        {
            "number" => Number,
            "task" => Held,
            "alias" => Named,
            "optional task" => OptionalHeld,
            "optional alias" => OptionalNamed,
            _ => null,
        };
    }

    private sealed class Value(IMistType type) : IFailureValue
    {
        public IMistType Type => type;
    }

    private sealed class Steps(string context, string? target) : ITaskDropSteps
    {
        public List<string> Events { get; } = [];

        public Value Called { get; } = new(Number);

        public Value Absent { get; } = new(Number);

        public MemberAnswer Answer { get; } = new(new NotFoundResult(), Held, false);

        public bool Lacks { get; init; }

        public IMistType? Owner { get; private set; }

        public IFailureValue? Receiver { get; private set; }

        public IMistType? Present { get; private set; }

        public MemberAnswer Given { get; private set; }

        public IMistType? Target => Typed(target);

        public bool IsAsync => context.Contains("async");

        public bool IsOutsideBody => context.Contains("outside");

        public bool IsInLambda => context.Contains("lambda");

        public bool IsConditionalCall(IFailureValue invocation)
        {
            return context.Contains("conditional");
        }

        public IMistType? OptionalInner(IMistType subject)
        {
            return ReferenceEquals(subject, OptionalHeld) ? Held : ReferenceEquals(subject, OptionalNamed) ? Named : null;
        }

        public MemberAnswer Resolve(IMistType owner, string name)
        {
            Assert.Equal("Drop", name);
            Owner = owner;
            Events.Add("resolve");
            return Answer;
        }

        public bool HasMethods(LookupResult found)
        {
            Assert.Same(Answer.Found, found);
            return !Lacks;
        }

        public IFailureValue Missing()
        {
            Events.Add("missing");
            return Absent;
        }

        public IFailureValue Call(IFailureValue held, string name, MemberAnswer answer, IMistType? present, bool isImplicit)
        {
            Assert.Equal("Drop", name);
            (Receiver, Given, Present) = (held, answer, present);
            Events.Add(isImplicit ? "call implicit" : "call written");
            return Called;
        }
    }
}