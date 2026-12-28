using Mist.ProgramAnalysis.Flow;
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
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class ReplacementLifetimePlanTests
{
    private readonly LifetimeFragments f = new();

    [Fact]
    public void StoringTheSetterInputTransfersItsDutyAndReplacesTheBackingValue()
    {
        var token = HandBuiltModel.Class("Token");
        token.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant };
        var storage = Backing(f.Optional(token));
        var read = Ref(storage.Value);
        var assignment = Write(storage.Property, read);
        var body = HandBuiltModel.Block(Run(assignment));

        var plan = LocalLifetimes.Plan(new FlowGraphs(), body, f.Function("Set", body, storage.Input), backing: storage);

        Assert.True(plan.Replaces(assignment, out var owner));
        Assert.Null(owner);
        Assert.Equal(ConstructionFact.Constructed, plan.ConstructionBefore(assignment));
        Assert.True(plan.Follows(storage.Input));
        Assert.Equal(LifetimeRelease.Guarded, plan.ReleaseOf(storage.Input));
        var transfer = Assert.Single(plan.MarksAfter(read));
        Assert.Same(storage.Input, transfer.Owner);
        Assert.False(transfer.Owned);
    }

    [Fact]
    public void ACopyReplacesStorageWithoutTransferringTheSetterInput()
    {
        var storage = Backing(f.Shared);
        var read = Ref(storage.Value);
        var copy = new CloneExpression(HandBuiltModel.Node(), read);
        var assignment = Write(storage.Property, copy);
        var body = HandBuiltModel.Block(Run(assignment));

        var plan = LocalLifetimes.Plan(new FlowGraphs(), body, f.Function("Set", body, storage.Input), backing: storage);

        Assert.True(plan.Replaces(assignment, out _));
        Assert.False(plan.Follows(storage.Input));
        Assert.Empty(plan.MarksAfter(read));
        Assert.Empty(plan.MarksAfter(copy));
    }

    [Fact]
    public void OnlyTheBranchStoringTheInputHandsItOn()
    {
        var storage = Backing(f.Token);
        var direct = Write(storage.Property, Ref(storage.Value));
        var other = Write(storage.Property, Ref(f.Local("value")));
        var body = HandBuiltModel.Block(f.If(HandBuiltModel.Block(Run(direct)), HandBuiltModel.Block(Run(other))));

        var plan = LocalLifetimes.Plan(new FlowGraphs(), body, f.Function("Set", body, storage.Input), backing: storage);

        Assert.True(plan.Replaces(direct, out _));
        Assert.True(plan.Replaces(other, out _));
        Assert.Equal(LifetimeRelease.Guarded, plan.ReleaseOf(storage.Input));
        Assert.Same(storage.Input, Assert.Single(plan.MarksAfter(direct.Value)).Owner);
        Assert.Empty(plan.MarksAfter(other.Value));
    }

    [Fact]
    public void CoalescingAndAnotherPropertyLeaveTheSetterDutyAlone()
    {
        var storage = Backing(f.Optional(f.Shared));
        var skipped = Write(storage.Property, Ref(storage.Value), coalescing: true);
        var other = Write(new Property(storage.Property.Name, storage.ClosedType, default), Ref(storage.Value));
        var body = HandBuiltModel.Block(Run(skipped), Run(other));

        var plan = LocalLifetimes.Plan(new FlowGraphs(), body, f.Function("Set", body, storage.Input), backing: storage);

        Assert.False(plan.Replaces(skipped, out _));
        Assert.False(plan.Replaces(other, out _));
        Assert.False(plan.Follows(storage.Input));
        Assert.Empty(plan.MarksAfter(skipped.Value));
        Assert.Empty(plan.MarksAfter(other.Value));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheClosedTypeDecidesTheDutyEvenForAnUnreachedWrite(bool relevant)
    {
        var storage = Backing(f.Open()) with { ClosedType = relevant ? f.Shared : f.Int32 };
        var assignment = Write(storage.Property, Ref(storage.Value));
        var body = HandBuiltModel.Block(new ReturnStatement(null, f.Void), Run(assignment));

        var plan = LocalLifetimes.Plan(new FlowGraphs(), body, f.Function("Set", body, storage.Input), backing: storage);

        Assert.Equal(relevant, plan.Replaces(assignment, out _));
        Assert.Equal(relevant, plan.Follows(storage.Input));
        Assert.Equal(relevant, plan.MarksAfter(assignment.Value).Any(mark => mark.Owner == storage.Input));
    }

    private static BackingStorage Backing(IMistType type)
    {
        return new(new Property("Item", type, default), new LocalVariable("value", type), new Parameter("value", type), type);
    }

    private static AssignmentExpression Write(Property property, Expression value, bool coalescing = false)
    {
        var field = new BackingFieldReferenceExpression(HandBuiltModel.Node(), property);
        return new AssignmentExpression(HandBuiltModel.Node(), field, value, property.Type, coalescing);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AssignmentEndsTheValueHeldByALocal(bool relevant)
    {
        var type = relevant ? f.Shared : f.Token;
        var local = f.Local("slot", type);
        var assignment = Assign(local, f.New(2, type));
        var declaration = Declare(local, f.New(1, type));
        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(declaration, Run(assignment)));

        Assert.True(plan.Replaces(assignment, out var owner));
        Assert.Same(local, owner);
        Assert.Equal(LifetimeRelease.Guarded, plan.ReleaseOf(local));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AssignmentEndsAValueWhoseDropIsInherited(bool isStruct)
    {
        var type = f.Inheriting(isStruct);
        var local = f.Local("slot", type);
        var assignment = Assign(local, Made(type));
        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(Declare(local, Made(type)), Run(assignment)));

        Assert.True(plan.Replaces(assignment, out var owner));
        Assert.Same(local, owner);
        Assert.Equal(LifetimeRelease.Guarded, plan.ReleaseOf(local));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnInheritedDropRunsOnlyWhereTheReplacedValueIsStillHeld(bool everyPath)
    {
        var type = f.Inheriting(isStruct: true);
        var local = f.Local("slot", type);
        var assignment = Assign(local, Made(type));
        var taken = Run(f.Call(new Method("Take", f.Void, [new Parameter("t", type)], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink }, Ref(local)));
        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(
            Declare(local, Made(type)), everyPath ? taken : f.If(HandBuiltModel.Block(taken)), Run(assignment)));

        Assert.Equal(!everyPath, plan.Replaces(assignment, out _));
        Assert.Equal(LifetimeRelease.Guarded, plan.ReleaseOf(local));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AScopeExitKeepsNoInheritedDropAReplacementMayHaveRun(bool replaced)
    {
        var type = f.Inheriting(isStruct: true);
        var source = f.Local("source", type);
        var slot = f.Local("slot", type);
        List<Statement> statements = [Declare(source, Made(type)), Declare(slot, f.Selected("switch", Ref(source), Made(type)))];
        if(replaced)
        {
            statements.Add(Run(Assign(slot, Made(type))));
        }

        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block([.. statements]));

        Assert.Equal(LifetimeRelease.Guarded, plan.ReleaseOf(source));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AParameterAChainClauseNamesIsNotEndedByItsReplacement(bool chained)
    {
        var type = f.Inheriting(isStruct: true);
        var parameter = Owned("t", type);
        var assignment = new AssignmentExpression(HandBuiltModel.Node(), Ref(parameter), Made(type), type);
        var constructor = new Constructor("Holder", f.Holder, [parameter], default)
        {
            DeclaringType = f.Holder,
            Body = HandBuiltModel.Block(Run(assignment)),
            ChainKind = chained ? ConstructorChainKind.This : ConstructorChainKind.None,
        };

        if(chained)
        {
            constructor.ChainedConstructor = new Constructor("Holder", f.Holder, [Owned("u", type)], default) { DeclaringType = f.Holder };
            constructor.ChainArgumentsList.Add(Ref(parameter));
        }

        var plan = LocalLifetimes.Plan(new FlowGraphs(), constructor.Body, constructor);

        Assert.Equal(!chained, plan.Replaces(assignment, out _));
    }

    [Theory]
    [InlineData("move")]
    [InlineData("drop")]
    [InlineData("empty")]
    public void AnAssignmentToAnEmptyOwnerDoesNotEndItsOldValue(string shape)
    {
        var local = f.Local("slot");
        var assignment = Assign(local, f.New(2));
        var declaration = Declare(local, shape == "empty" ? null : f.New(1));
        var statements = new List<Statement> { declaration };
        if(shape == "move")
        {
            statements.Add(Declare(f.Local("other"), Ref(local)));
        }
        else if(shape == "drop")
        {
            statements.Add(Run(Drop(local)));
        }

        statements.Add(Run(assignment));
        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block([.. statements]));

        Assert.False(plan.Replaces(assignment, out _));
    }

    [Fact]
    public void AJoinOfLiveAndMovedPathsGuardsTheReplacement()
    {
        var local = f.Local("slot");
        var assignment = Assign(local, f.New(2));
        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(
            Declare(local, f.New(1)), f.If(HandBuiltModel.Block(Run(Drop(local)))), Run(assignment)));

        Assert.True(plan.Replaces(assignment, out var owner));
        Assert.Same(local, owner);
        Assert.True(plan.NeedsFlag(local));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AFieldOverwriteEndsItsValueUnlessItIsTheFirstConstructionStore(bool constructor)
    {
        var first = new AssignmentExpression(HandBuiltModel.Node(), new FieldReferenceExpression(HandBuiltModel.Node(), f.First), f.New(1), f.Token);
        var next = new AssignmentExpression(HandBuiltModel.Node(), new FieldReferenceExpression(HandBuiltModel.Node(), f.First), f.New(2), f.Token);
        var body = HandBuiltModel.Block(Run(first), Run(next));
        var method = constructor ? new Constructor("Holder", f.Holder, [], default) { Body = body }
            : new Method("Update", f.Void, [], default) { Body = body };
        var plan = LocalLifetimes.Plan(new FlowGraphs(), body, method, f.Holder);

        Assert.Equal(!constructor, plan.Replaces(first, out _));
        Assert.True(plan.Replaces(next, out _));
    }

    [Fact]
    public void TheFirstStaticConstructionStoreDoesNotEndAValue()
    {
        var field = new Field("Held", f.Shared, OwnershipKind.Unrestricted, new MemberModifiers { IsStatic = true }) { DeclaringType = f.Holder };
        f.Holder.FieldsList.Add(field);
        var first = new AssignmentExpression(HandBuiltModel.Node(), new FieldReferenceExpression(HandBuiltModel.Node(), field), f.New(1, f.Shared), f.Shared);
        var next = new AssignmentExpression(HandBuiltModel.Node(), new FieldReferenceExpression(HandBuiltModel.Node(), field), f.New(2, f.Shared), f.Shared);
        var body = HandBuiltModel.Block(Run(first), Run(next));
        var constructor = new Constructor("Holder", f.Holder, [], new MemberModifiers { IsStatic = true }) { Body = body };
        var plan = LocalLifetimes.Plan(new FlowGraphs(), body, constructor, f.Holder);

        Assert.False(plan.Replaces(first, out _));
        Assert.True(plan.Replaces(next, out _));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void AnUninitializedStaticRelevantStructUsesRuntimeConstructionState(bool constructor, bool qualified)
    {
        var (type, field) = StaticStruct(initialized: false);
        var first = StoreInto(field, type, qualified);
        var next = StoreInto(field, type, qualified);
        var plan = PlanOf(HandBuiltModel.Block(Run(first), Run(next)), constructor);

        Assert.True(plan.Replaces(first, out var firstOwner));
        Assert.True(plan.Replaces(next, out var nextOwner));
        Assert.Null(firstOwner);
        Assert.Null(nextOwner);
        Assert.Equal(ConstructionFact.PathDependent, plan.ConstructionBefore(first));
        Assert.Equal(ConstructionFact.PathDependent, plan.ConstructionBefore(next));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EqualBranchFactsKeepTheSameConstructionDecision(bool initialized)
    {
        var (type, _) = StaticStruct(initialized: false);
        var local = f.Local("slot", type);
        var node = HandBuiltModel.Node();
        var assignment = Assign(local, new DefaultExpression(node, type));
        var declaration = Declare(local, initialized ? new DefaultExpression(node, type) : null);
        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(declaration, f.If(HandBuiltModel.Block()), Run(assignment)));

        Assert.Equal(initialized ? ConstructionFact.Constructed : ConstructionFact.Empty, plan.ConstructionBefore(assignment));
        Assert.Equal(initialized, plan.Replaces(assignment, out _));
    }

    [Fact]
    public void AJoinOfEmptyAndConstructedPathsNeedsTheStoredState()
    {
        var (type, _) = StaticStruct(initialized: false);
        var local = f.Local("slot", type);
        var node = HandBuiltModel.Node();
        var branch = Run(Assign(local, new DefaultExpression(node, type)));
        var assignment = Assign(local, new DefaultExpression(node, type));
        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(Declare(local, null), f.If(HandBuiltModel.Block(branch)), Run(assignment)));

        Assert.Equal(ConstructionFact.PathDependent, plan.ConstructionBefore(assignment));
        Assert.True(plan.Replaces(assignment, out _));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    public void StaticReplacementInsideAGenericBodyPlansCleanupForRelevantPayloads(bool union, bool relevant)
    {
        var parameter = new TypeParameter("T", 0, f.Box.Scope, f.Box);
        if(relevant)
        {
            parameter.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Relevant));
        }

        var type = union ? (IMistType)new UnionType([parameter, f.Int32]) : parameter;
        var field = new Field("Slot", type, OwnershipKind.Unrestricted, new MemberModifiers { IsStatic = true }) { DeclaringType = f.Box };
        f.Box.FieldsList.Add(field);
        var assignment = new AssignmentExpression(HandBuiltModel.Node(), new FieldReferenceExpression(HandBuiltModel.Node(), field),
            Ref(f.Local("next", type)), type);

        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(Run(assignment)));

        Assert.Equal(relevant, plan.Replaces(assignment, out var owner));
        Assert.Null(owner);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void AStoreToAStaticStructFieldWithAnInitializerEndsItsOldValueOnce(bool constructor, bool qualified)
    {
        var (type, field) = StaticStruct(initialized: true);
        var store = StoreInto(field, type, qualified);
        var plan = PlanOf(HandBuiltModel.Block(Run(store)), constructor);

        Assert.True(plan.Replaces(store, out var owner));
        Assert.Null(owner);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ALocalTakeEndsTheOldReceiverNotTheValueTakenFromTheSource(bool relevant)
    {
        var type = relevant ? f.Shared : f.Token;
        var ownership = relevant ? OwnershipKind.Unrestricted : OwnershipKind.Owned;
        var a = f.Local("a", f.Optional(type), ownership);
        var b = f.Local("b", a.Type, ownership);
        var taken = new ReplaceExpression(HandBuiltModel.Node(), Ref(b), new VoidLiteralExpression(HandBuiltModel.Node(), VoidReading.Absence, b.Type), b.Type, isTake: true);
        var assignment = Assign(a, taken);
        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(Declare(a, f.New(1, type)), Declare(b, f.New(2, type)), Run(assignment)));

        Assert.True(plan.Replaces(assignment, out var owner));
        Assert.Same(a, owner);
        Assert.Equal(LifetimeRelease.AtExit, plan.ReleaseOf(b));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ForgettableDisciplinesDoNotEndWithAnImplicitDrop(bool affine)
    {
        var type = affine ? f.Once : f.Plain;
        var a = f.Local("a", type);
        var assignment = Assign(a, f.New(2, type));
        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(Declare(a, f.New(1, type)), Run(assignment)));

        Assert.False(plan.Replaces(assignment, out _));
    }

    [Fact]
    public void ARelevantReturnKeepsTheLocalRelease()
    {
        var local = f.Local("shared", f.Shared);
        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(Declare(local, f.New(1, f.Shared)), Return(Ref(local))));

        Assert.Equal(LifetimeRelease.AtExit, plan.ReleaseOf(local));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnImplicitTemporaryPatternOwnsTheMatchedValue(bool switched)
    {
        var source = f.New(1);
        var binding = f.Local("bound");
        var pattern = new TypeTestPattern(HandBuiltModel.Node(), f.Token, binding);
        var arm = new SwitchArm(HandBuiltModel.Node(), pattern, null, HandBuiltModel.Literal(f.Int32, 1));
        var test = new IsPatternExpression(HandBuiltModel.Node(), source, pattern, f.Boolean);
        var branch = new IfStatement(test, HandBuiltModel.Block(), null);
        var root = switched ? HandBuiltModel.Block(Return(new SwitchExpression(HandBuiltModel.Node(), source, [arm], f.Int32))) : HandBuiltModel.Block(branch);

        var plan = LocalLifetimes.Plan(new FlowGraphs(), root);

        var handoff = Assert.IsType<PatternHandoff>(Assert.Single(plan.Bound(switched ? arm : branch)));
        Assert.True(handoff.Temporary);
        Assert.Equal(LifetimeRelease.Guarded, plan.ReleaseOf(binding));
    }

    [Fact]
    public void ATemporarySwitchWithoutAnOwningArmStillHoldsTheScrutinee()
    {
        var source = f.New(1);
        var arm = new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), source.Type, null), null, HandBuiltModel.Literal(f.Int32, 0));
        var choice = new SwitchExpression(HandBuiltModel.Node(), source, [arm], f.Int32);
        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(Return(choice)));

        Assert.True(plan.HoldsScrutinee(choice));
        Assert.Empty(plan.Bound(arm));
    }

    [Fact]
    public void ATemporaryWithAnUnownedPatternBindingIsHeldByTheStatement()
    {
        var source = f.New(1);
        var test = new IsPatternExpression(HandBuiltModel.Node(), source, new TypeTestPattern(HandBuiltModel.Node(), f.Int32, f.Local("other", f.Int32)), f.Boolean);
        var branch = new IfStatement(test, HandBuiltModel.Block(), null);

        Assert.Same(source, Assert.Single(LentValues.Once(new FlowGraphs(), branch)));
    }

    private (StructType Type, Field Field) StaticStruct(bool initialized)
    {
        var type = HandBuiltModel.Struct("Counted");
        type.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant };
        type.MethodsList.Add(new Method("Drop", f.Void, [], default) { DeclaringType = type });
        var field = new Field("Held", type, OwnershipKind.Unrestricted, new MemberModifiers { IsStatic = true }) { DeclaringType = f.Holder };
        if(initialized)
        {
            field.Initializer = new NewExpression(HandBuiltModel.Node(), type, [], null, [], []);
        }

        f.Holder.FieldsList.Add(field);
        return (type, field);
    }

    private AssignmentExpression StoreInto(Field field, StructType type, bool qualified)
    {
        Expression target = qualified
            ? new MemberAccessExpression(HandBuiltModel.Node(), new TypeReferenceExpression(HandBuiltModel.Node(), f.Holder), field.Name, type, member: new FieldResult(field, f.Holder, []))
            : new FieldReferenceExpression(HandBuiltModel.Node(), field);

        return new AssignmentExpression(HandBuiltModel.Node(), target, new NewExpression(HandBuiltModel.Node(), type, [], null, [], []), type);
    }

    private LifetimePlan PlanOf(Block body, bool constructor)
    {
        return constructor
            ? LocalLifetimes.Plan(new FlowGraphs(), body, new Constructor("Holder", f.Holder, [], new MemberModifiers { IsStatic = true }) { Body = body }, f.Holder)
            : LocalLifetimes.Plan(new FlowGraphs(), body);
    }
}