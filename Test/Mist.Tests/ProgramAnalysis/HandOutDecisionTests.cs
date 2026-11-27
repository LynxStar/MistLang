using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// ownership-v3 Requirement 2's decisions over types alone: which destination an Owned_Value may not reach, which
/// receiver it may not be, and which narrowing cannot prove an Owned_Value.
/// </summary>
[Trait("Tier", "1")]
public sealed class HandOutDecisionTests
{
    private readonly HandBuiltModel model = new();
    private readonly AbstractType shape = new("IShape", "Probe", new Scope(null), null, null);
    private readonly AbstractType greeting = new("IGreeting", "Probe", new Scope(null), null, null);
    private readonly ClassType engine = HandBuiltModel.OwnedClass("Engine");
    private readonly ClassType motor;
    private readonly ClassType ticket = OwnedSlotFragments.Class("Ticket", new MemberModifiers { Discipline = SubstructuralDiscipline.Linear });
    private readonly ClassType error = HandBuiltModel.Class("ErrorCode");
    private readonly CloneDerivation clones;

    public HandOutDecisionTests()
    {
        engine.BaseAbstractTypes.Add(shape);
        engine.BaseAbstractTypes.Add(greeting);
        motor = HandBuiltModel.Class("Motor", engine);
        clones = new CloneDerivation([engine, motor, ticket, error, shape, greeting]);
    }

    [Theory]
    [InlineData("Engine to an abstract type it implements")]
    [InlineData("Engine to unknown")]
    [InlineData("Engine to an unconstrained type parameter")]
    [InlineData("Engine to a function type")]
    [InlineData("Engine? to IShape?")]
    [InlineData("(Engine, Engine) to (Engine, IShape)")]
    [InlineData("a linear value to unknown")]
    [InlineData("a type parameter constrained owned to IShape")]
    public void AnOwnedValueMeetingASharedReferenceIsRefused(string pair)
    {
        var (from, to) = Pair(pair);

        Assert.True(HandOuts.Refuses(from, to, clones, model.Interner));
    }

    [Theory]
    [InlineData("int to unknown")]
    [InlineData("Engine to Engine")]
    [InlineData("Engine to Engine?")]
    [InlineData("Motor to its owned base Engine")]
    [InlineData("Engine to a type parameter constrained owned")]
    [InlineData("Ticket | ErrorCode to ErrorCode")]
    [InlineData("(Engine, int) to (Engine, int)")]
    [InlineData("an ordinary class to IShape")]
    public void AValueThatStaysOwnedOrIsNotAnOwnedValueIsAdmitted(string pair)
    {
        var (from, to) = Pair(pair);

        Assert.False(HandOuts.Refuses(from, to, clones, model.Interner));
    }

    [Theory]
    [InlineData("unknown", true)]
    [InlineData("IShape", true)]
    [InlineData("Engine", false)]
    [InlineData("Engine?", false)]
    [InlineData("void", false)]
    public void ANarrowingToAnOwnedValueIsUnprovenUnlessItsOperandIsOwned(string operand, bool unproven)
    {
        var from = operand switch
        {
            "unknown" => UnknownType.Instance,
            "IShape" => shape,
            "Engine" => engine,
            "void" => model.Type("Void"),
            _ => model.Interner.GetOrCreateUnionType([engine, model.Type("Void")]),
        };
        var to = operand == "void" ? model.Interner.GetOrCreateUnionType([engine, model.Type("Void")]) : motor;

        Assert.Equal(unproven, HandOuts.Unproven(from, to, clones, model.Interner));
    }

    [Fact]
    public void ANarrowingToAnOrdinaryTypeProvesNothingAndRefusesNothing()
    {
        Assert.False(HandOuts.Unproven(UnknownType.Instance, error, clones, model.Interner));
    }

    [Theory]
    [InlineData("default implementation", "Engine", "IGreeting")]
    [InlineData("default implementation", "owned type parameter", "IGreeting")]
    [InlineData("abstract slot", "Engine", null)]
    [InlineData("default implementation", "int", null)]
    [InlineData("extension of unknown", "Engine", "unknown")]
    [InlineData("extension of Engine", "Engine", null)]
    [InlineData("extension of a type parameter", "Engine", null)]
    [InlineData("static member of an abstract type", "Engine", null)]
    public void AMemberWhoseThisIsASharedReferenceIsRefusedOnAnOwnedValueReceiver(string callee, string receiver, string? refusedAs)
    {
        var receiverType = receiver switch
        {
            "Engine" => (IMistType)engine,
            "int" => model.Type("Int32"),
            _ => Constrained(TypeParameterConstraintKind.Owned),
        };

        var refusal = HandOuts.ReceiverRefusal(Callee(callee), receiverType, clones, model.Interner);

        Assert.Equal(refusedAs, refusal is null ? null : refusal is UnknownType ? "unknown" : ((MistType)refusal).Name);
    }

    [Fact]
    public void AReceiverRefusedByAGenericExtensionNamesTheClosedReceiverType()
    {
        var store = new AbstractType("IStore<>", "Probe", new Scope(null), null, null);
        var item = DeclarationFragments.Parameter(store, store.Scope, "T");
        var closed = new Method("Peek", model.Type("Int32"), [], DeclarationFragments.Public)
        {
            DeclaringBlock = new ExtensionBlock("self", "Probe", new Scope(null), null) { ResolvedReceiverType = model.Interner.GetOrCreateConstructedType(store, [item]) },
            BlockClosing = TypeSubstitution.ForParameters([item], [model.Type("Int32")]),
            Body = HandBuiltModel.Block(),
        };

        var refusal = Assert.IsType<ConstructedType>(HandOuts.ReceiverRefusal(closed, engine, clones, model.Interner));

        Assert.Same(model.Type("Int32"), Assert.Single(refusal.TypeArguments));
    }

    [Theory]
    [InlineData("a .NET-projected callee", true)]
    [InlineData("an intrinsic callee", true)]
    [InlineData("a callee of an intrinsic type", true)]
    [InlineData("a node-less parameter of a Mist callee", false)]
    [InlineData("a Mist parameter", false)]
    [InlineData("a parameter of a specialized extension member", false)]
    [InlineData("a function value", false)]
    [InlineData("a .NET-projected property", true)]
    [InlineData("a Mist property", false)]
    public void OnlyADotNetDestinationTakesWhatItIsGiven(string destination, bool foreign)
    {
        var parameter = new Parameter("s", shape) { DeclarationNode = DeclarationFragments.At<ParameterNode>() };
        var host = HandBuiltModel.Class("Host");
        var (callee, target) = destination switch
        {
            "a .NET-projected callee" => (Method(new MemberModifiers { IsClrProjected = true }, host, parameter), parameter),
            "an intrinsic callee" => (Method(new MemberModifiers { IsIntrinsic = true }, host, parameter), parameter),
            "a callee of an intrinsic type" => (Method(default, model.Type("String"), parameter), parameter),
            "a node-less parameter of a Mist callee" => (Method(default, host, new Parameter("s", shape)), new Parameter("s", shape)),
            "a Mist parameter" => (Method(default, host, parameter), parameter),
            "a parameter of a specialized extension member" => Specialized(parameter),
            "a function value" => (null, null),
            "a .NET-projected property" => (null, new Property("P", shape, new MemberModifiers { IsClrProjected = true })),
            _ => (null, new Property("P", shape, default) { DeclaringType = host }),
        };

        Assert.Equal(foreign, HandOuts.Taken(callee, target));
    }

    private (IMistType From, IMistType To) Pair(string pair)
    {
        var optionalEngine = model.Interner.GetOrCreateUnionType([engine, model.Type("Void")]);

        return pair switch
        {
            "Engine to an abstract type it implements" => (engine, shape),
            "Engine to unknown" => (engine, UnknownType.Instance),
            "Engine to an unconstrained type parameter" => (engine, Constrained(null)),
            "Engine to a function type" => (engine, model.Interner.GetOrCreateFunctionType([engine], model.Type("Int32"))),
            "Engine? to IShape?" => (optionalEngine, model.Interner.GetOrCreateUnionType([shape, model.Type("Void")])),
            "(Engine, Engine) to (Engine, IShape)" => (model.Interner.GetOrCreateTupleType([engine, engine]), model.Interner.GetOrCreateTupleType([engine, shape])),
            "a linear value to unknown" => (ticket, UnknownType.Instance),
            "a type parameter constrained owned to IShape" => (Constrained(TypeParameterConstraintKind.Owned), shape),
            "int to unknown" => (model.Type("Int32"), UnknownType.Instance),
            "Engine to Engine" => (engine, engine),
            "Engine to Engine?" => (engine, optionalEngine),
            "Motor to its owned base Engine" => (motor, engine),
            "Engine to a type parameter constrained owned" => (engine, Constrained(TypeParameterConstraintKind.Owned)),
            "Ticket | ErrorCode to ErrorCode" => (model.Interner.GetOrCreateUnionType([ticket, error]), error),
            "(Engine, int) to (Engine, int)" => (model.Interner.GetOrCreateTupleType([engine, model.Type("Int32")]), model.Interner.GetOrCreateTupleType([engine, model.Type("Int32")])),
            _ => (error, shape),
        };
    }

    private Method Callee(string callee)
    {
        var greet = new Method("Describe", model.Type("String"), [], DeclarationFragments.Public)
        {
            DeclaringType = greeting,
            Body = callee == "abstract slot" ? null : HandBuiltModel.Block(),
        };

        if(callee == "static member of an abstract type")
        {
            return new Method("Make", model.Type("String"), [], DeclarationFragments.Public with { IsStatic = true }) { DeclaringType = greeting, Body = HandBuiltModel.Block() };
        }

        if(!callee.StartsWith("extension", StringComparison.Ordinal))
        {
            return greet;
        }

        IMistType extended = callee switch
        {
            "extension of unknown" => UnknownType.Instance,
            "extension of Engine" => engine,
            _ => Constrained(null),
        };

        return new Method("Describe", model.Type("String"), [], DeclarationFragments.Public)
        {
            DeclaringBlock = new ExtensionBlock("self", "Probe", new Scope(null), null) { ResolvedReceiverType = extended },
            Body = HandBuiltModel.Block(),
        };
    }

    private static (Method, object) Specialized(Parameter declared)
    {
        var closedParameter = new Parameter(declared.Name, declared.Type);
        var closed = new Method("Take", declared.Type, [closedParameter], default) { SourceDeclaration = new Method("Take", declared.Type, [declared], default) };
        return (closed, closedParameter);
    }

    private static Method Method(MemberModifiers modifiers, MemberType owner, Parameter parameter)
    {
        return new Method("Take", owner, [parameter], modifiers) { DeclaringType = owner };
    }

    private static TypeParameter Constrained(TypeParameterConstraintKind? kind)
    {
        var holder = HandBuiltModel.Class("Holder<>");
        var parameter = DeclarationFragments.Parameter(holder, holder.Scope, "T");
        if(kind is { } constraint)
        {
            parameter.ConstraintsList.Add(new KeywordConstraint(constraint));
        }

        return parameter;
    }
}