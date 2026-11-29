using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// Over hand-built bodies: a copy of <c>this</c> that a use needs owned is a clone, which only reads <c>this</c>, except in the
/// type's own <c>Clone()</c>, where that clone would be the member calling itself; a member with no clause handing an
/// unclonable <c>this</c>, a class or a struct the binder could not copy, to an owned parameter, a Mist one or a .NET one
/// that may take it, or storing it into an Owning_Slot, takes <c>this</c> owned, and so does an extension member handing its
/// receiver; a declared lease of a field of <c>this</c> raises the inferred tier; a local assigned after its declaration infers
/// as an initialized one; and one mistake is reported once.
/// </summary>
[Trait("Tier", "2")]
public sealed class SelfCopyInferenceTests
{
    private readonly OwnedSlotFragments f = new();

    [Theory]
    [InlineData("Copy", ThisTier.ReadonlyRef, true)]
    [InlineData("Clone", ThisTier.Borrowed, false)]
    public void AReturnedCopyOfThisIsAClone_ExceptInTheTypesOwnClone(string member, ThisTier needed, bool cloned)
    {
        var (method, copy) = ReturnsACopyOfThis(member);
        using var entered = Enter();

        Assert.Equal(needed, new ThisTiers().Inferred(method));
        Assert.Equal(cloned, !LocalOwnership.IsElided(copy));
    }

    [Theory]
    [InlineData("Copy", new string[0])]
    [InlineData("Clone", new[] { "MIST0264", "MIST0263" })]
    public void AReturnedCopyOfThisInTheTypesOwnCloneIsRefusedAsReturningThisIs(string member, string[] expected)
    {
        var (method, _) = ReturnsACopyOfThis(member);
        using var entered = Enter();

        var found = new IProgramAnalyzer[] { new OwnershipAnalyzer(), new TierInferenceAnalyzer() }
            .SelectMany(analyzer => f.Model.Analyze(analyzer, method.Body!, owner: f.Engine, member: method)).Select(diagnostic => diagnostic.Number.Value);

        Assert.Equal(expected, found);
    }

    [Fact]
    public void AHandOffOfThisInTheTypesOwnCloneIsNotCloned()
    {
        var self = new CloneExpression(HandBuiltModel.Node(), This(f.Engine)) { PendingSelf = true };
        var keep = Static("Keep", f.Void, Parameter("e", f.Engine, OwnershipKind.Owned));
        var copy = new CloneExpression(HandBuiltModel.Node(), This(f.Engine)) { PendingSelf = true };
        _ = f.Body(f.Engine, "Give", null, Run(Pass(keep, copy)));
        _ = Owned("Clone", HandBuiltModel.Block(Run(Pass(keep, self)), new ReturnStatement(New(f.Engine), f.Engine)));
        using var entered = Enter();

        Assert.True(LocalOwnership.IsElided(self));
        Assert.False(LocalOwnership.IsElided(copy));
    }

    [Theory]
    [InlineData("linear", ThisTier.Owned)]
    [InlineData("affine", ThisTier.Owned)]
    [InlineData("clonable plain owned", ThisTier.None)]
    [InlineData("unclonable plain owned", ThisTier.Owned)]
    [InlineData("ordinary", ThisTier.None)]
    [InlineData("linear, to a .NET callee", ThisTier.Owned)]
    [InlineData("unclonable plain owned, to a .NET callee", ThisTier.Owned)]
    [InlineData("clonable plain owned, to a .NET callee", ThisTier.None)]
    [InlineData("unclonable owned struct", ThisTier.Owned)]
    [InlineData("clonable owned struct", ThisTier.None)]
    public void HandingAnUnclonableThisToAnOwnedParameterTakesItOwned(string kind, ThisTier needed)
    {
        ConcreteType type = kind switch
        {
            "linear" or "linear, to a .NET callee" => f.Ticket,
            "affine" => Class("Stub", new MemberModifiers { Discipline = SubstructuralDiscipline.Affine }),
            "clonable plain owned" or "clonable plain owned, to a .NET callee" => Class("Gear", new MemberModifiers { IsOwned = true }),
            "unclonable plain owned" or "unclonable plain owned, to a .NET callee" => f.Engine,
            "unclonable owned struct" => Declared(new StructType("Hull", "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>())),
            "clonable owned struct" => Declared(new StructType("Rim", "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>())),
            _ => f.Counter,
        };
        Expression self = This(type);
        var held = Declared(new ClassType("Gear", "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>()));
        if(kind.StartsWith("clonable", StringComparison.Ordinal))
        {
            var cloned = type is StructType ? held : type;
            cloned.MethodsList.Add(new Method("Clone", cloned, [], DeclarationFragments.Public with { IsOwned = true }) { DeclaringType = cloned });
        }
        else
        {
            _ = Hold(held, "Clone", f.Int32);
        }

        if(type is StructType)
        {
            _ = Hold(type, "Hub", held);
        }

        if(kind.StartsWith("clonable", StringComparison.Ordinal) || type is StructType)
        {
            self = new CloneExpression(HandBuiltModel.Node(), self, copiesOwnedFields: type is StructType) { PendingSelf = true };
        }

        if(type is StructType)
        {
            f.Model.Model.Clones = new CloneDerivation([type, held]);
        }

        using var entered = type is StructType ? Enter(type, held) : null;
        var burn = Static("Burn", f.Void, Parameter("t", type, OwnershipKind.Owned));
        if(kind.EndsWith(".NET callee", StringComparison.Ordinal))
        {
            burn = new Method("Burn", f.Void, [Parameter("t", type, OwnershipKind.Owned)], new MemberModifiers { IsStatic = true, IsClrProjected = true }) { DeclaringType = HandBuiltModel.Class("Registry") };
        }

        var give = f.Body(type, "Give", null, Run(Pass(burn, self)));

        Assert.Equal(needed, new ThisTiers().Inferred(give));
    }

    [Theory]
    [InlineData(true, "a copy", OwnershipKind.Owned, true)]
    [InlineData(true, "a copy", OwnershipKind.Borrowed, false)]
    [InlineData(true, "a copy of a copy", OwnershipKind.Owned, true)]
    [InlineData(true, "a selection", OwnershipKind.Owned, true)]
    [InlineData(true, "a selection", OwnershipKind.Borrowed, false)]
    [InlineData(true, "a construction", OwnershipKind.Owned, true)]
    [InlineData(true, "a construction", OwnershipKind.Borrowed, false)]
    [InlineData(true, "a declared binding", OwnershipKind.Owned, true)]
    [InlineData(true, "a declared binding", OwnershipKind.Frozen, false)]
    [InlineData(false, "a copy", OwnershipKind.Owned, true)]
    [InlineData(false, "a copy of a copy", OwnershipKind.Owned, true)]
    [InlineData(false, "a copy of a copy", OwnershipKind.Borrowed, false)]
    [InlineData(false, "a selection", OwnershipKind.Owned, true)]
    [InlineData(false, "a construction", OwnershipKind.Owned, true)]
    [InlineData(false, "a declared binding", OwnershipKind.Owned, true)]
    public void AnUnclonableThisReachingAnOwnedDestinationThroughAnyFormTakesItOwned(bool linear, string form, OwnershipKind taken, bool owned)
    {
        var type = linear ? f.Ticket : f.Engine;
        var me = Local("me", type, infers: true);
        var you = Local("you", type, infers: true);
        var holder = Class("Holder", linear ? new MemberModifiers { Discipline = SubstructuralDiscipline.Linear } : new MemberModifiers { IsOwned = true });
        var made = new Constructor("Holder", holder, [Parameter("t", type, taken)], DeclarationFragments.Public) { DeclaringType = holder, Body = HandBuiltModel.Block() };
        var burn = Static("Burn", f.Void, Parameter("t", type, taken));
        Statement[] body = form switch
        {
            "a copy" => [Declare(me, This(type)), Run(Pass(burn, Ref(me)))],
            "a copy of a copy" => [Declare(me, This(type)), Declare(you, Ref(me)), Run(Pass(burn, Ref(you)))],
            "a selection" => [Run(Pass(burn, Switch(This(type))))],
            "a construction" => [Run(new NewExpression(HandBuiltModel.Node(), holder, [This(type)], made, [], [type]))],
            _ => [Declare(Local("me", type, taken), This(type))],
        };
        var give = f.Body(type, "Give", null, body);

        Assert.Equal(owned, new ThisTiers().Inferred(give) == ThisTier.Owned);
    }

    [Theory]
    [InlineData(true, "a borrowed ref slot", true)]
    [InlineData(true, "an owned field of a borrowed holder", true)]
    [InlineData(true, "a ref local naming an owned local", true)]
    [InlineData(true, "a ref local naming a borrowed local", false)]
    [InlineData(false, "a borrowed ref slot", true)]
    [InlineData(false, "a ref local naming an owned local", true)]
    public void AnUnclonableThisStoredIntoAnOwningSlotTakesItOwned(bool linear, string slot, bool owned)
    {
        var type = linear ? f.Ticket : f.Engine;
        var holder = Class("Nest", linear ? new MemberModifiers { Discipline = SubstructuralDiscipline.Linear } : new MemberModifiers { IsOwned = true });
        var held = Hold(holder, "C", type);
        var named = Local("k", type, slot == "a ref local naming a borrowed local" ? OwnershipKind.Borrowed : OwnershipKind.Owned);
        var alias = new LocalVariable("r", type) { IsRef = true, Referent = Ref(named) };
        Statement[] body = slot switch
        {
            "a borrowed ref slot" => [Run(Assign(Ref(new LocalVariable("slot", type) { IsRef = true, Ownership = OwnershipKind.Borrowed, Parameter = Parameter("slot", type, OwnershipKind.Borrowed, isRef: true) }), This(type)))],
            "an owned field of a borrowed holder" => [Run(Assign(Access(Ref(Bound(Parameter("n", holder, OwnershipKind.Borrowed))), held), This(type)))],
            _ => [Declare(named, New(type)), Declare(alias, Ref(named)), Run(Assign(Ref(alias), This(type)))],
        };
        var give = f.Body(type, "Give", null, body);

        Assert.Equal(owned, new ThisTiers().Inferred(give) == ThisTier.Owned);
    }

    [Theory]
    [InlineData("a copy")]
    [InlineData("a copy of a copy")]
    [InlineData("a selection")]
    public void AClonableThisTheBinderClonedForAnOwnedDestinationLeavesThisUntaken(string form)
    {
        var gear = Class("Gear", new MemberModifiers { IsOwned = true });
        gear.MethodsList.Add(new Method("Clone", gear, [], DeclarationFragments.Public with { IsOwned = true }) { DeclaringType = gear });
        var me = Local("me", gear, infers: true);
        var you = Local("you", gear, infers: true);
        var burn = Static("Burn", f.Void, Parameter("t", gear, OwnershipKind.Owned));
        Statement[] body = form switch
        {
            "a copy" => [Declare(me, Into(me, This(gear))), Run(Pass(burn, From(me)))],
            "a copy of a copy" => [Declare(me, Into(me, This(gear))), Declare(you, Into(you, Ref(me), from: me)), Run(Pass(burn, From(you)))],
            _ => [Run(Pass(burn, new CloneExpression(HandBuiltModel.Node(), Switch(This(gear))) { PendingSelf = true }))],
        };
        var give = f.Body(gear, "Give", null, body);

        Assert.NotEqual(ThisTier.Owned, new ThisTiers().Inferred(give));
    }

    [Theory]
    [InlineData("a copy handed on", "Clone", new[] { "MIST0264" })]
    [InlineData("a copy handed on", "Copy", new string[0])]
    [InlineData("a copy of a copy returned", "Clone", new[] { "MIST0264", "MIST0263" })]
    [InlineData("a copy of a copy returned", "Copy", new string[0])]
    [InlineData("a copy bound owned", "Clone", new[] { "MIST0264" })]
    [InlineData("a copy bound owned", "Copy", new string[0])]
    [InlineData("a copy selected and handed on", "Clone", new[] { "MIST0264" })]
    [InlineData("a copy selected and handed on", "Copy", new string[0])]
    [InlineData("a selection of this and a construction", "Clone", new[] { "MIST0264" })]
    [InlineData("a selection of this and a construction", "Copy", new string[0])]
    public void ACopyOfThisInTheTypesOwnCloneIsRefusedAndClonedElsewhere(string shape, string member, string[] expected)
    {
        var me = Local("me", f.Engine, infers: true);
        var you = Local("you", f.Engine, infers: true);
        var x = Local("x", f.Engine, OwnershipKind.Owned);
        var keep = Static("Keep", f.Void, Parameter("e", f.Engine, OwnershipKind.Owned));
        Statement[] body = shape switch
        {
            "a copy handed on" => [Declare(me, Into(me, This(f.Engine))), Run(Pass(keep, From(me))), new ReturnStatement(New(f.Engine), f.Engine)],
            "a copy of a copy returned" => [Declare(me, Into(me, This(f.Engine))), Declare(you, Into(you, Ref(me), from: me)), new ReturnStatement(Ref(you), f.Engine)],
            "a copy bound owned" => [Declare(me, Into(me, This(f.Engine))), Declare(x, From(me)), new ReturnStatement(Ref(x), f.Engine)],
            "a copy selected and handed on" => [Declare(me, Into(me, This(f.Engine))), Run(Pass(keep, new CloneExpression(HandBuiltModel.Node(), Switch(Ref(me))) { PendingSelf = true })),
                new ReturnStatement(New(f.Engine), f.Engine)],
            _ => [Declare(me, Into(me, Switch(This(f.Engine), New(f.Engine)))), new ReturnStatement(Ref(me), f.Engine)],
        };
        if(member != "Clone")
        {
            f.Engine.MethodsList.Add(new Method("Clone", f.Engine, [], DeclarationFragments.Public with { IsOwned = true }) { DeclaringType = f.Engine });
        }

        var method = Owned(member, HandBuiltModel.Block(body));
        using var entered = Enter();

        var found = new IProgramAnalyzer[] { new OwnershipAnalyzer(), new TierInferenceAnalyzer() }
            .SelectMany(analyzer => f.Model.Analyze(analyzer, method.Body!, owner: f.Engine, member: method)).Select(diagnostic => diagnostic.Number.Value);

        Assert.Equal(expected, found);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void AStructsFieldCopyOfThisInItsOwnCloneIsAConstructionAndStaysMade(bool copiesOwnedFields, bool elided)
    {
        var copy = new CloneExpression(HandBuiltModel.Node(), This(f.Margin), copiesOwnedFields) { PendingSelf = true };
        var clone = new Method("Clone", f.Margin, [], DeclarationFragments.Public with { IsOwned = true })
        {
            DeclaringType = f.Margin,
            Body = HandBuiltModel.Block(new ReturnStatement(copy, f.Margin)),
        };
        f.Margin.MethodsList.Add(clone);
        using var entered = Enter(f.Margin);

        Assert.Equal(elided, LocalOwnership.IsElided(copy));
    }

    [Theory]
    [InlineData(null, false, new string[0])]
    [InlineData(ThisTier.Borrowed, false, new[] { "MIST0264" })]
    [InlineData(null, true, new string[0])]
    [InlineData(ThisTier.Borrowed, true, new[] { "MIST0264" })]
    public void AnUnclonableThisHandedToAnOwnedParameterIsAdmittedWhereTheMemberInfersOwned(ThisTier? declared, bool extension, string[] expected)
    {
        var burn = Static("Burn", f.Void, Parameter("t", f.Ticket, OwnershipKind.Owned));
        var block = new ExtensionBlock("self", "Probe", new Scope(null), null) { ResolvedReceiverType = f.Ticket, Receiver = new LocalVariable("self", f.Ticket) { IsReceiver = true } };
        var give = extension
            ? new Method("Give", f.Void, [], DeclarationFragments.Public)
            {
                DeclaringBlock = block,
                DeclaredThisTier = declared,
                Body = HandBuiltModel.Block(Run(Pass(burn, Ref(block.Receiver!)))),
            }
            : f.Body(f.Ticket, "Give", declared, Run(Pass(burn, This(f.Ticket))));

        var found = f.Model.Analyze(new OwnershipAnalyzer(), give.Body!, owner: extension ? null : f.Ticket, member: give).Select(diagnostic => diagnostic.Number.Value);

        Assert.Equal(expected, found);
    }

    [Theory]
    [InlineData(OwnershipKind.Borrowed, "an owned field", ThisTier.Borrowed)]
    [InlineData(OwnershipKind.Frozen, "an owned field", ThisTier.Frozen)]
    [InlineData(OwnershipKind.Borrowed, "a copyable field", ThisTier.None)]
    public void ADeclaredLeaseOfAFieldOfThisRaisesTheInferredTier(OwnershipKind lease, string field, ThisTier needed)
    {
        var car = Class("Car", new MemberModifiers { IsOwned = true });
        var held = Hold(car, "Main", field == "an owned field" ? f.Engine : f.Int32);
        var local = Local("b", held.Type, lease);
        var tune = f.Body(car, "Tune", null, Declare(local, Access(This(car), held)));

        Assert.Equal(needed, new ThisTiers().Inferred(tune));
    }

    [Fact]
    public void ADeclaredLeaseOfAFieldOfThisInAMemberWithAClauseLeavesTheClauseToJudgeIt()
    {
        var car = Class("Car", new MemberModifiers { IsOwned = true });
        var held = Hold(car, "Main", f.Engine);
        var tune = f.Body(car, "Tune", ThisTier.Frozen, Declare(Local("b", f.Engine, OwnershipKind.Borrowed), Access(This(car), held)));

        Assert.Equal(ThisTier.None, new ThisTiers().Inferred(tune));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void ALocalAssignedAfterItsDeclarationInfersAsAnInitializedOneDoes(bool sourceChangedWhileLent, bool fails)
    {
        var b = Local("b", f.Engine, infers: true);
        var c = Local("c", f.Engine, infers: true);
        Statement[] between = sourceChangedWhileLent ? [Run(CallOn(Ref(b), f.Rev))] : [];
        var body = HandBuiltModel.Block([Declare(b, New(f.Engine)), Declare(c, null), Run(Assign(Ref(c), Into(c, Ref(b), from: b))), .. between, Run(CallOn(Ref(c), f.Rev))]);

        Assert.Equal(fails, LocalOwnership.For(body).Failed(c));
    }

    [Theory]
    [InlineData("returned", false, new[] { "MIST0508", "MIST0229", "MIST0264", "MIST0263" })]
    [InlineData("passed", false, new[] { "MIST0229", "MIST0264", "MIST0264" })]
    [InlineData("returned", true, new[] { "MIST0508", "MIST0229", "MIST0264", "MIST0263" })]
    [InlineData("passed", true, new[] { "MIST0229", "MIST0264", "MIST0264" })]
    public void ACopyOfAReadingLeaseThatCannotBeOwnedIsReported(string use, bool generic, string[] expected)
    {
        IMistType type = f.Ticket;
        if(generic)
        {
            var t = DeclarationFragments.Parameter(f.Counter, f.Counter.Scope, "T");
            t.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Linear));
            type = t;
        }

        var x = Bound(Parameter("x", type, OwnershipKind.Frozen));
        var y = Local("y", type, infers: true);
        var burn = Static("Burn", f.Void, Parameter("t", type, OwnershipKind.Owned));
        Statement last = use == "returned" ? new ReturnStatement(Ref(y), type) : Run(Pass(burn, Ref(y)));
        var id = new Method("Id", use == "returned" ? type : f.Void, [x.Parameter!], DeclarationFragments.Public with { IsStatic = true, IsOwned = use == "returned" })
        {
            DeclaringType = f.Counter,
            Body = HandBuiltModel.Block(Declare(y, Ref(x)), last),
        };

        var found = new IProgramAnalyzer[] { new OwnershipAnalyzer(), new TierInferenceAnalyzer() }
            .SelectMany(analyzer => f.Model.Analyze(analyzer, id.Body!, owner: f.Counter, member: id)).Select(diagnostic => diagnostic.Number.Value);

        Assert.Equal(expected, found);
    }

    [Theory]
    [InlineData("the IClonable slot", false)]
    [InlineData("a call that does not return owned", true)]
    public void ALocalHoldingAnIClonableSlotCloneIsNotJudgedAgain(string call, bool fails)
    {
        var abstraction = new AbstractType("IClonable<>", "Standard", new Scope(null), null, null);
        var slot = call == "the IClonable slot"
            ? new Method("Clone", f.Engine, [], DeclarationFragments.Public) { DeclaringType = abstraction }
            : new Method("Peek", f.Engine, [], DeclarationFragments.Public) { DeclaringType = Class("Other", default) };
        var x = Local("x", abstraction);
        var y = Local("y", f.Engine, infers: true);
        var body = HandBuiltModel.Block(Declare(y, CallOn(Ref(x), slot)), Run(CallOn(Ref(y), f.Rev)));

        Assert.Equal(fails, LocalOwnership.For(body).Failed(y));
    }

    [Theory]
    [InlineData(1, new[] { "MIST0229" })]
    [InlineData(2, new[] { "MIST0229", "MIST0227" })]
    public void AnOwnedLocalWhoseInitializerMoveIsRefusedHoldsNoLeaseOfTheSlot(int passes, string[] expected)
    {
        var holder = Bound(Parameter("h", f.Rig, OwnershipKind.Borrowed));
        var x = Local("x", f.Engine, OwnershipKind.Owned);
        var keep = Static("Keep", f.Void, Parameter("e", f.Engine, OwnershipKind.Owned));
        var body = HandBuiltModel.Block([Declare(x, Access(Ref(holder), f.First)), .. Enumerable.Range(0, passes).Select(_ => Run(Pass(keep, Ref(x))))]);

        var found = f.Model.Analyze(new OwnershipAnalyzer(), body).Select(diagnostic => diagnostic.Number.Value);

        Assert.Equal(expected, found);
    }

    private (Method Method, CloneExpression Copy) ReturnsACopyOfThis(string name)
    {
        var me = Local("me", f.Engine, infers: true);
        var copy = Into(me, This(f.Engine));
        if(name != "Clone")
        {
            f.Engine.MethodsList.Add(new Method("Clone", f.Engine, [], DeclarationFragments.Public with { IsOwned = true }) { DeclaringType = f.Engine });
        }

        return (Owned(name, HandBuiltModel.Block(Declare(me, copy), new ReturnStatement(Ref(me, 41), f.Engine))), copy);
    }

    private Method Owned(string name, Block body)
    {
        var method = new Method(name, f.Engine, [], DeclarationFragments.Public with { IsOwned = true })
        {
            DeclaringType = f.Engine,
            DeclarationNode = DeclarationFragments.At<MethodDeclarationNode>(41),
            Body = body,
        };
        f.Engine.MethodsList.Add(method);
        return method;
    }

    private static T Declared<T>(T type)
        where T : ConcreteType
    {
        type.Modifiers = new MemberModifiers { IsOwned = true, Accessibility = Accessibility.Public };
        return type;
    }

    private IDisposable Enter(params DeclaredType[] more)
    {
        var unit = new CompilationUnit { SourcePath = "hand-built.mist" };
        unit.Types.Add(f.Engine);
        unit.Types.AddRange(more);
        f.Model.Model.AddSelfAssembly("Probe", isLibrary: true).CompilationUnits.Add(unit);
        return FlowGraphs.Enter(f.Model.Model);
    }

    private static CloneExpression Into(LocalVariable into, Expression source, LocalVariable? from = null)
    {
        return new CloneExpression(source.Node, source) { PendingInto = into, PendingFrom = from };
    }

    private static CloneExpression From(LocalVariable from)
    {
        return new CloneExpression(HandBuiltModel.Node(), Ref(from)) { PendingFrom = from };
    }

    private static SwitchExpression Switch(params Expression[] results)
    {
        return new SwitchExpression(HandBuiltModel.Node(), HandBuiltModel.Literal(results[0].Type, 0),
            [.. results.Select(result => new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), result.Type, null), null, result))], results[0].Type);
    }

    private static InvocationExpression Pass(Method method, params Expression[] arguments)
    {
        return new InvocationExpression(
            HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), method), arguments, method.ReturnType, method,
            [.. method.ParametersList.Select(parameter => parameter.Type)]);
    }
}