using System.Reflection;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class CallableValueDecisionTests
{
    private static readonly ClassType Plain = HandBuiltModel.Class("Plain");
    private static readonly ClassType Lifted = HandBuiltModel.Class("Lifted");
    private static readonly ClassType Present = HandBuiltModel.Class("Present");
    private static readonly ClassType Owner = HandBuiltModel.Class("Owner");
    private static readonly ClassType Named = HandBuiltModel.Class("Named");
    private static readonly ClassType TypeValue = HandBuiltModel.Class("Type");
    private static readonly FunctionType Function = new([], Plain);

    [Fact]
    public void TheSelectedTargetHoldsTheRules()
    {
        var target = typeof(CallableValueDecisionTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;
        var compiler = typeof(PostfixBinder).Assembly;

        Assert.All([typeof(CallableValues), typeof(ICallabilityQueries), typeof(CallRefusal), typeof(FunctionInvocations), typeof(IFunctionInvocationSteps)], type =>
        {
            Assert.Equal(target, type.Assembly.GetName().Name);
            Assert.Equal(target == compiler.GetName().Name, compiler.GetType(type.FullName!) is not null);
        });
    }

    [Theory]
    [InlineData("function", true)]
    [InlineData("plain", false)]
    [InlineData("lifted function", true)]
    [InlineData("lifted plain", false)]
    [InlineData("refined function", true)]
    [InlineData("newtype function", true)]
    [InlineData("newtype plain", false)]
    [InlineData("newtype unresolved", false)]
    [InlineData("nested", true)]
    public void ATypeIsCalledThroughWhateverWrapsItsFunction(string shape, bool expected)
    {
        IMistType subject = shape switch
        {
            "function" => Function,
            "plain" => Plain,
            "lifted function" or "lifted plain" => Lifted,
            "refined function" => HandBuiltModel.Refined(Function),
            "newtype function" => HandBuiltModel.Newtype("Handler", Function),
            "newtype plain" => HandBuiltModel.Newtype("Handler", Plain),
            "newtype unresolved" => HandBuiltModel.Newtype("Handler", null!),
            _ => HandBuiltModel.Newtype("Outer", HandBuiltModel.Refined(Lifted)),
        };

        Assert.Equal(expected, CallableValues.IsCallable(subject, new Callee { LiftedTo = shape == "lifted plain" ? Plain : Function }));
    }

    [Theory]
    [InlineData("field", "Owner:instance")]
    [InlineData("property", "Owner:instance")]
    [InlineData("field static", "Named:static")]
    [InlineData("field conditional", "Present:instance")]
    [InlineData("field callable", "")]
    [InlineData("field reported", "")]
    [InlineData("field unsettled", "")]
    [InlineData("field silent", "")]
    [InlineData("none", "")]
    [InlineData("type", "")]
    [InlineData("bare", "")]
    public void AnExtensionIsSoughtOnlyForStoredMembersThatCannotBeCalled(string kind, string sought)
    {
        var callee = Callee.Of(kind);

        var group = CallableValues.ExtensionGroup(callee, callee);

        Assert.Equal(sought, string.Join(" ", callee.Events));
        Assert.Equal(sought.Length > 0 ? callee.Grouped : null, group);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(null)]
    public void AnAnswerWithoutMethodsIsNoGroup(int? count)
    {
        var callee = Callee.Of("field");
        callee.MethodCount = count;

        Assert.Null(CallableValues.ExtensionGroup(callee, callee));
    }

    [Theory]
    [InlineData("bare", "Plain:value:", "")]
    [InlineData("unnamed", "Plain::", "")]
    [InlineData("field", "Plain:value:First,Second", "offer Owner:instance")]
    [InlineData("field static", "Plain:value:First,Second", "offer Named:static")]
    [InlineData("field conditional", "Present:value:First,Second", "offer Present:instance")]
    [InlineData("type name", "Type::", "")]
    [InlineData("dependent name", "Plain::", "")]
    public void ARefusalNamesWhatWasReadAndWhereAnExtensionIsOffered(string kind, string refusal, string events)
    {
        var callee = Callee.Of(kind);

        var found = Assert.NotNull(CallableValues.RefusalOf(callee, callee));

        Assert.Equal(refusal, $"{found.Type.Name}:{found.Name}:{string.Join(",", found.Offering)}");
        Assert.Equal(events, string.Join(" ", callee.Events));
    }

    [Theory]
    [InlineData("bare callable")]
    [InlineData("bare reported")]
    [InlineData("bare unsettled")]
    [InlineData("bare silent")]
    [InlineData("bare placeholder")]
    [InlineData("type name reported")]
    public void ACalleeThatIsCallableFailedOrUnfinishedIsNotRefused(string kind)
    {
        var callee = Callee.Of(kind);

        Assert.Null(CallableValues.RefusalOf(callee, callee));
        Assert.Empty(callee.Events);
    }

    private sealed class Value(IMistType type) : IFailureValue
    {
        public IMistType Type => type;
    }

    private sealed class Callee : ICallee, ICalleeAccess, ICallabilityQueries
    {
        private string kind = "";

        public static Callee Of(string kind)
        {
            return new Callee { kind = kind, Name = kind == "unnamed" ? null : "value", Value = new Value(kind.Contains("callable") ? Function : Plain) };
        }

        public IMistType LiftedTo { get; init; } = Function;

        public int? MethodCount { get; set; } = 1;

        public List<string> Events { get; } = [];

        public IFailureValue Grouped { get; } = new Value(Plain);

        public IFailureValue Value { get; private init; } = new Value(Plain);

        public string? Name { get; private init; }

        public IMistType? NamedType => kind.StartsWith("type name") ? Plain : kind == "dependent name" ? Named : null;

        public bool IsPlaceholder => kind.Contains("placeholder");

        public bool IsReported => kind.Contains("reported");

        public ICalleeAccess? Access => kind.Split(' ')[0] is "field" or "property" or "none" || kind == "type" ? this : null;

        public IFailureValue Receiver { get; } = new Value(Owner);

        public IMistType? NamedReceiver => kind.Contains("static") ? Named : null;

        public LookupResult? Member => kind.Split(' ')[0] switch
        {
            "field" => new FieldResult(new Field("value", Plain, OwnershipKind.Unrestricted, default), Owner, []),
            "property" => new PropertyResult(new Property("value", Plain, default), Owner, []),
            "type" => new TypeResult(Plain),
            _ => null,
        };

        public bool IsConditional => kind.Contains("conditional");

        public IMistType? PresentType => null;

        public IMistType Expand(IMistType subject)
        {
            return subject;
        }

        IMistType ICallabilityQueries.Present(IMistType subject)
        {
            return ReferenceEquals(subject, Lifted) ? LiftedTo
                : IsConditional && (ReferenceEquals(subject, Plain) || ReferenceEquals(subject, Owner)) ? Present
                : subject;
        }

        public IFunctionType? Shape(IMistType subject)
        {
            return subject as IFunctionType;
        }

        public bool IsUnsettled(IMistType subject)
        {
            return kind.Contains("unsettled");
        }

        public bool AnswersMembers(IMistType subject)
        {
            return !kind.Contains("silent");
        }

        IMistType ICallabilityQueries.TypeValue()
        {
            return TypeValue;
        }

        public ExtensionAnswer FindExtensions(IMistType receiver, bool isStatic)
        {
            Events.Add(Site(receiver, isStatic));
            return new ExtensionAnswer(new NotFoundResult(), null);
        }

        public IReadOnlyList<IMethod>? Methods(LookupResult found)
        {
            return MethodCount is { } count ? [.. Enumerable.Repeat(new Method("value", Plain, [], default), count)] : null;
        }

        public IFailureValue Group(ExtensionAnswer answer)
        {
            return Grouped;
        }

        public IReadOnlyList<string> Offering(IMistType receiver, string name, bool isStatic)
        {
            Events.Add($"offer {Site(receiver, isStatic)}");
            return ["First", "Second"];
        }

        private static string Site(IMistType receiver, bool isStatic)
        {
            return $"{receiver.Name}:{(isStatic ? "static" : "instance")}";
        }
    }
}