using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// Over hand-built bodies: a copy of <c>this</c> that a use needs owned is a clone, which only reads <c>this</c>, except in the
/// type's own <c>Clone()</c>, where that clone would be the member calling itself; a member handing an unclonable <c>this</c>
/// to an owned parameter takes <c>this</c> owned; a declared lease of a field of <c>this</c> raises the inferred tier; a local
/// assigned after its declaration infers as an initialized one; and one mistake is reported once.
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
        using var entered = Enter(method);

        Assert.Equal(needed, new ThisTiers().Inferred(method));
        Assert.Equal(cloned, !LocalOwnership.IsElided(copy));
    }

    [Theory]
    [InlineData("Copy", new string[0])]
    [InlineData("Clone", new[] { "MIST0263" })]
    public void AReturnedCopyOfThisInTheTypesOwnCloneIsRefusedOnceAsReturningThisIs(string member, string[] expected)
    {
        var (method, _) = ReturnsACopyOfThis(member);
        using var entered = Enter(method);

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
        var other = f.Body(f.Engine, "Give", null, Run(Pass(keep, copy)));
        var clone = Owned("Clone", HandBuiltModel.Block(Run(Pass(keep, self)), new ReturnStatement(New(f.Engine), f.Engine)));
        using var entered = Enter(clone);

        Assert.True(LocalOwnership.IsElided(self));
        Assert.False(LocalOwnership.IsElided(copy));
        Assert.NotNull(other.Body);
    }

    [Theory]
    [InlineData("linear", ThisTier.Owned)]
    [InlineData("affine", ThisTier.Owned)]
    [InlineData("plain owned", ThisTier.None)]
    [InlineData("ordinary", ThisTier.None)]
    public void HandingALinearOrAffineThisToAnOwnedParameterTakesItOwned(string kind, ThisTier needed)
    {
        var type = kind switch
        {
            "linear" => f.Ticket,
            "affine" => Class("Stub", new MemberModifiers { Discipline = SubstructuralDiscipline.Affine }),
            "plain owned" => f.Engine,
            _ => f.Counter,
        };
        var burn = Static("Burn", f.Void, Parameter("t", type, OwnershipKind.Owned));
        var give = f.Body(type, "Give", null, Run(Pass(burn, This(type))));

        Assert.Equal(needed, new ThisTiers().Inferred(give));
    }

    [Theory]
    [InlineData(null, new string[0])]
    [InlineData(ThisTier.Borrowed, new[] { "MIST0264" })]
    public void AnUnclonableThisHandedToAnOwnedParameterIsAdmittedWhereTheMemberInfersOwned(ThisTier? declared, string[] expected)
    {
        var burn = Static("Burn", f.Void, Parameter("t", f.Ticket, OwnershipKind.Owned));
        var give = f.Body(f.Ticket, "Give", declared, Run(Pass(burn, This(f.Ticket))));

        var found = f.Model.Analyze(new OwnershipAnalyzer(), give.Body!, owner: f.Ticket, member: give).Select(diagnostic => diagnostic.Number.Value);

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
    [InlineData("returned", new[] { "MIST0263" })]
    [InlineData("passed", new[] { "MIST0569" })]
    public void ACopyOfAReadingLeaseThatCannotBeOwnedIsReportedOnce(string use, string[] expected)
    {
        var x = Bound(Parameter("x", f.Ticket, OwnershipKind.Frozen));
        var y = Local("y", f.Ticket, infers: true);
        var burn = Static("Burn", f.Void, Parameter("t", f.Ticket, OwnershipKind.Owned));
        Statement last = use == "returned" ? new ReturnStatement(Ref(y), f.Ticket) : Run(Pass(burn, Ref(y)));
        var id = new Method("Id", use == "returned" ? f.Ticket : f.Void, [x.Parameter!], DeclarationFragments.Public with { IsStatic = true, IsOwned = use == "returned" })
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
        var abstraction = new AbstractType("IClonable<>", "Standard", new ProgramModel.Model.Scopes.Scope(null), null, null);
        var slot = call == "the IClonable slot"
            ? new Method("Clone", f.Engine, [], DeclarationFragments.Public) { DeclaringType = abstraction }
            : new Method("Peek", f.Engine, [], DeclarationFragments.Public) { DeclaringType = Class("Other", default) };
        var x = Local("x", abstraction);
        var y = Local("y", f.Engine, infers: true);
        var body = HandBuiltModel.Block(Declare(y, CallOn(Ref(x), slot)), Run(CallOn(Ref(y), f.Rev)));

        Assert.Equal(fails, LocalOwnership.For(body).Failed(y));
    }

    [Theory]
    [InlineData(true, new string[0])]
    [InlineData(false, new[] { "MIST0227" })]
    public void AnOwnedLocalWhoseInitializerMoveIsRefusedHoldsNoLeaseOfTheSlot(bool refusedOnce, string[] expected)
    {
        var holder = Bound(Parameter("h", f.Rig, OwnershipKind.Borrowed));
        var x = Local("x", f.Engine, OwnershipKind.Owned);
        var keep = Static("Keep", f.Void, Parameter("e", f.Engine, OwnershipKind.Owned));
        Statement[] uses = refusedOnce ? [Run(Pass(keep, Ref(x)))] : [Run(Pass(keep, Ref(x))), Run(Pass(keep, Ref(x)))];
        Expression initial = refusedOnce ? Access(Ref(holder), f.First) : New(f.Engine);
        var body = HandBuiltModel.Block([Declare(x, initial), .. uses]);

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

    private IDisposable Enter(Method method)
    {
        var unit = new CompilationUnit { SourcePath = "hand-built.mist" };
        unit.Types.Add(f.Engine);
        f.Model.Model.AddSelfAssembly("Probe", isLibrary: true).CompilationUnits.Add(unit);
        _ = method;
        return FlowGraphs.Enter(f.Model.Model);
    }

    private static CloneExpression Into(LocalVariable into, Expression source, LocalVariable? from = null)
    {
        return new CloneExpression(source.Node, source) { PendingInto = into, PendingFrom = from };
    }

    private static InvocationExpression Pass(Method method, params Expression[] arguments)
    {
        return new InvocationExpression(
            HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), method), arguments, method.ReturnType, method,
            [.. method.ParametersList.Select(parameter => parameter.Type)]);
    }
}