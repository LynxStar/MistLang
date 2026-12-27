using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

public sealed class InheritedDropLifetimeTests
{
    private readonly LifetimeFragments f = new();

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("class")]
    [InlineData("struct")]
    [InlineData("grandchild")]
    [InlineData("field")]
    [InlineData("field of an affine base")]
    public void ALinearTypeRunsTheDropItInherits(string shape)
    {
        var derived = (ConcreteType)f.Inheriting(isStruct: shape is not "class");
        var inherited = ((ConcreteType)derived.BaseType!).MethodsList[0];
        var type = shape switch
        {
            "grandchild" => Linear("Grandchild", derived),
            "field" => Holding(Linear("Container"), derived),
            "field of an affine base" => Linear("Container", Holding(HandBuiltModel.Struct("Base"), derived, SubstructuralDiscipline.Affine)),
            _ => derived,
        };

        Assert.Equal([(inherited, false)], PurityJudge.Drops(CloneDerivation.Empty, type, awaitable: false));
        Assert.True(LocalLifetimes.IsTracked(new FlowGraphs(), type));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(false)]
    [InlineData(true)]
    public void ARelevantTypeRunsTheDropItInherits(bool isStruct)
    {
        var derived = (ConcreteType)f.Inheriting(isStruct, SubstructuralDiscipline.Relevant);
        var inherited = ((ConcreteType)derived.BaseType!).MethodsList[0];

        Assert.Equal([(inherited, false)], PurityJudge.Drops(CloneDerivation.Empty, derived, awaitable: false));
        Assert.True(LocalLifetimes.IsRelevant(new FlowGraphs(), derived));
        Assert.Equal(isStruct, ReplacementLifetimes.TracksConstruction(new FlowGraphs(), derived));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(SubstructuralDiscipline.None)]
    [InlineData(SubstructuralDiscipline.Affine)]
    public void ATypeOwedNoDropAtItsScopeExitFollowsNoneItInherits(SubstructuralDiscipline discipline)
    {
        var derived = f.Inheriting(isStruct: false, discipline);

        Assert.Empty(PurityJudge.Drops(CloneDerivation.Empty, derived, awaitable: false));
        Assert.False(LocalLifetimes.IsTracked(new FlowGraphs(), derived) || LocalLifetimes.IsRelevant(new FlowGraphs(), derived) || LocalLifetimes.IsScoped(new FlowGraphs(), derived));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void ADropDeclaredOnTheTypeHidesTheOneItInherits()
    {
        var derived = (ConcreteType)f.Inheriting(isStruct: true);
        var own = new Method("Drop", f.Void, [], default) { DeclaringType = derived };
        derived.MethodsList.Add(own);

        Assert.Equal([(own, false)], PurityJudge.Drops(CloneDerivation.Empty, derived, awaitable: false));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void ACycleOfBasesInheritsNoDrop()
    {
        var first = Linear("First");
        first.BaseType = Linear("Second", first);

        Assert.Empty(PurityJudge.Drops(CloneDerivation.Empty, first, awaitable: false));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false)]
    [InlineData(true)]
    public void ADiscardedTemporaryEndsWhereItsDropIsInherited(bool isStruct)
    {
        var made = Made(f.Inheriting(isStruct));

        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(Run(made)));

        Assert.True(plan.EndsAtStatement(made));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false)]
    [InlineData(true)]
    public void ARelevantValueEndsWhereItIsDiscardedAndWhereItIsReplaced(bool isStruct)
    {
        var type = f.Inheriting(isStruct, SubstructuralDiscipline.Relevant);
        var local = f.Local("d", type);
        var discarded = Made(type);
        var assignment = Assign(local, Made(type));

        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(Run(discarded), Declare(local, Made(type)), Run(assignment)));

        Assert.True(plan.EndsAtStatement(discarded));
        Assert.True(plan.Replaces(assignment, out _));
        Assert.Equal(LifetimeRelease.Guarded, plan.ReleaseOf(local));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AValueAssignedAfterAMoveIsReleasedWhereItsDropIsInherited()
    {
        var type = f.Inheriting(isStruct: true);
        var local = f.Local("d", type);
        var assignment = Assign(local, Made(type));

        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(Declare(local, Made(type)), Run(f.Call(Taking(type), Ref(local))), Run(assignment)));

        Assert.False(plan.Replaces(assignment, out _));
        Assert.Equal(LifetimeRelease.Guarded, plan.ReleaseOf(local));
        Assert.Equal([new LifetimeMark(local, Owned: true)], plan.MarksAfter(assignment));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AStoreEndsTheFieldsOldValueWhereItsDropIsInherited()
    {
        var type = f.Inheriting(isStruct: true);
        var store = Store(new Field("F", type, OwnershipKind.Unrestricted, default) { DeclaringType = f.Holder }, Made(type));

        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(Run(store)));

        Assert.True(plan.Replaces(store, out _));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AParameterStoredInAFieldIsNotReleasedByItsConstructorWhereItsDropIsInherited()
    {
        var type = f.Inheriting(isStruct: true);
        var parameter = Owned("t", type);
        var field = new Field("F", type, OwnershipKind.Unrestricted, default) { DeclaringType = f.Holder };
        var constructor = new Constructor("Holder", f.Holder, [parameter], default)
        {
            DeclaringType = f.Holder,
            Body = HandBuiltModel.Block(Run(Store(field, Ref(parameter)))),
        };

        var plan = LocalLifetimes.Plan(new FlowGraphs(), constructor.Body, constructor);

        Assert.Empty(DropInsertion.ReleasedParameters(constructor, constructor.Body, plan));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AnAssignmentToAPatternBindingEndsTheValueItTookWhereItsDropIsInherited()
    {
        var type = f.Inheriting(isStruct: true);
        var source = f.Local("d", type);
        var binding = f.Local("t", type, OwnershipKind.Owned);
        var assignment = Assign(binding, Made(type));

        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(
            Declare(source, Made(type)), new IfStatement(Moving(Ref(source), binding), HandBuiltModel.Block(Run(assignment)), null)));

        Assert.True(plan.Replaces(assignment, out var owner));
        Assert.Same(binding, owner);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AnIsPatternHandsItsTemporaryToABindingWhoseDropIsInherited()
    {
        var type = f.Inheriting(isStruct: false);
        var parent = ((ConcreteType)type).BaseType!;
        var made = f.Call(new Method("Make", parent, [], new MemberModifiers { IsStatic = true, IsOwned = true }) { DeclaringType = f.Sink });
        var binding = f.Local("f", type, OwnershipKind.Owned);
        var taken = Ref(binding);

        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(
            new IfStatement(Moving(made, binding), HandBuiltModel.Block(Run(f.Call(Taking(type), taken))), null)));

        var handoff = Assert.Single(plan.Handoffs);
        Assert.Same(binding, handoff.Site.Binding);
        Assert.Same(made, handoff.Holder);
        Assert.Equal([new LifetimeMark(binding, Owned: false)], plan.MarksAfter(taken));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("whole")]
    [InlineData("arm")]
    public void ALentTemporaryIsHeldForItsCallWhereItsDropIsInherited(string shape)
    {
        var type = f.Inheriting(isStruct: false);
        var look = new Method("Look", f.Void, [Owned("g", type, OwnershipKind.Borrowed)], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        var binding = f.Local("o", type, OwnershipKind.Owned);
        Expression held = shape == "whole" ? Made(type) : Ref(binding);
        var lent = shape == "whole" ? held : new SwitchExpression(HandBuiltModel.Node(), Made(type),
            [new SwitchArm(HandBuiltModel.Node(), new TypeTestPattern(HandBuiltModel.Node(), type, binding) { MovesScrutinee = true }, null, held)], type);

        Assert.Equal([held], LentValues.Of(new FlowGraphs(), f.Call(look, lent)).Select(found => found.Value));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("base of a class that drops", true)]
    [InlineData("subclass of that base", true)]
    [InlineData("optional field", true)]
    [InlineData("nothing to drop", false)]
    [InlineData("struct with an optional field", false)]
    public void ARelevantClassIsFollowedWhereItsReleaseIsSynthesized(string shape, bool followed)
    {
        var type = Synthesizing(shape);

        Assert.Empty(PurityJudge.Drops(CloneDerivation.Empty, type, awaitable: false));
        Assert.Equal(followed, LocalLifetimes.IsRelevant(new FlowGraphs(), type));
        Assert.False(LocalLifetimes.RunsKnownRelevantDrop(new FlowGraphs(), type));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("base of a class that drops")]
    [InlineData("optional field")]
    public void ARelevantValueEndsWhereItsHolderDoesWhenItsReleaseIsSynthesized(string shape)
    {
        var type = Synthesizing(shape);
        var make = new Method("Make", type, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        var discarded = f.Call(make);
        var local = f.Local("a", type);
        var assignment = Assign(local, f.Call(make));

        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(
            Run(discarded), Declare(local, f.Call(make)), Run(assignment), Run(f.Call(Taking(type), Ref(local)))));

        Assert.True(plan.EndsAtStatement(discarded));
        Assert.True(plan.Replaces(assignment, out var owner));
        Assert.Same(local, owner);
        Assert.NotEqual(LifetimeRelease.None, plan.ReleaseOf(local));
    }

    private ConcreteType Synthesizing(string shape)
    {
        ConcreteType type = shape.StartsWith("struct", StringComparison.Ordinal) ? HandBuiltModel.Struct("S") : HandBuiltModel.Class("A");
        type.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant };
        if(shape.EndsWith("optional field", StringComparison.Ordinal))
        {
            type.FieldsList.Add(new Field("Held", f.Optional(f.Shared), OwnershipKind.Unrestricted, default) { DeclaringType = type });
        }
        else if(shape != "nothing to drop")
        {
            type.DropsInSubclass = true;
        }

        if(shape != "subclass of that base")
        {
            return type;
        }

        var derived = HandBuiltModel.Class("B");
        derived.Modifiers = type.Modifiers;
        derived.BaseType = type;
        return derived;
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("base", true)]
    [InlineData("middle", true)]
    [InlineData("optional", true)]
    [InlineData("affine base", false)]
    [InlineData("no subclass drops", false)]
    public void ALinearBaseIsFollowedWhereOnlyASubclassDrops(string shape, bool followed)
    {
        var (parent, middle) = Hierarchy(shape == "affine base" ? SubstructuralDiscipline.Affine : SubstructuralDiscipline.Linear, drops: shape != "no subclass drops");
        IMistType type = shape switch { "middle" => middle, "optional" => f.Optional(parent), _ => parent };

        Assert.Equal(followed, LocalLifetimes.IsTracked(new FlowGraphs(), type));
        Assert.Empty(PurityJudge.Drops(CloneDerivation.Empty, type, awaitable: false));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false)]
    [InlineData(true)]
    public void AValueHeldAsABaseEndsWhereItIsDiscardedAndWhereItIsReplaced(bool asMiddle)
    {
        var (parent, middle) = Hierarchy(SubstructuralDiscipline.Linear, drops: true);
        var type = asMiddle ? middle : parent;
        var local = f.Local("a", type);
        var discarded = Made(type);
        var assignment = Assign(local, Made(type));

        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(Run(discarded), Declare(local, Made(type)), Run(assignment)));

        Assert.True(plan.EndsAtStatement(discarded));
        Assert.True(plan.Replaces(assignment, out _));
        Assert.Equal(LifetimeRelease.Guarded, plan.ReleaseOf(local));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("optional", true)]
    [InlineData("optional affine", true)]
    [InlineData("optional in a base", true)]
    [InlineData("optional in a field", true)]
    [InlineData("optional in a cycle", true)]
    [InlineData("cycle alone", false)]
    [InlineData("optional without a drop", false)]
    [InlineData("affine holder", false)]
    public void ALinearHolderOfAnOptionalDroppableFieldIsFollowed(string shape, bool followed)
    {
        var holder = shape == "affine holder" ? HandBuiltModel.Struct("Holder") : Linear("Holder");
        var type = shape switch
        {
            "optional affine" => With(holder, f.Optional(f.Once)),
            "optional in a base" => Linear("Below", With(holder, f.Optional(f.Token))),
            "optional in a field" => Holding(Linear("Outer"), With(holder, f.Optional(f.Token))),
            "optional in a cycle" => With(With(holder, f.Optional(holder)), f.Optional(f.Token)),
            "cycle alone" => With(holder, f.Optional(holder)),
            "optional without a drop" => With(holder, f.Optional(f.Int32)),
            _ => With(holder, f.Optional(f.Token)),
        };

        Assert.Equal(followed, LocalLifetimes.IsTracked(new FlowGraphs(), type));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(OwnershipKind.Borrowed, "AtExit")]
    [InlineData(OwnershipKind.Owned, "None")]
    public void AHolderOfAnOptionalFieldKeepsItsReleaseWhereItIsLent(OwnershipKind tier, string release)
    {
        var type = With(Linear("Holder"), f.Optional(f.Token));
        var local = f.Local("box", type);
        var fill = new Method("Fill", f.Void, [Owned("box", type, tier)], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };

        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(Declare(local, Made(type)), Run(f.Call(fill, Ref(local)))));

        Assert.Equal(release, plan.ReleaseOf(local).ToString());
    }

    private static StructType With(StructType holder, IMistType held)
    {
        holder.FieldsList.Add(new Field($"held{holder.FieldsList.Count}", held, OwnershipKind.Unrestricted, default) { DeclaringType = holder });
        return holder;
    }

    private (ClassType Parent, ClassType Middle) Hierarchy(SubstructuralDiscipline discipline, bool drops)
    {
        var parent = HandBuiltModel.Class("A");
        var middle = HandBuiltModel.Class("B");
        var leaf = HandBuiltModel.Class("C");
        parent.Modifiers = middle.Modifiers = leaf.Modifiers = new MemberModifiers { Discipline = discipline };
        middle.BaseType = parent;
        leaf.BaseType = middle;
        if(drops)
        {
            leaf.MethodsList.Add(new Method("Drop", f.Void, [], default) { DeclaringType = leaf });
        }

        DropSynthesis.MarkSubclassDrops([parent, middle, leaf]);
        return (parent, middle);
    }

    private Method Taking(MemberType type)
    {
        return new Method("Take", f.Void, [Owned("t", type)], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
    }

    private IsPatternExpression Moving(Expression scrutinee, LocalVariable binding)
    {
        return new IsPatternExpression(HandBuiltModel.Node(), scrutinee, new TypeTestPattern(HandBuiltModel.Node(), binding.Type, binding) { MovesScrutinee = true }, f.Boolean);
    }

    private static StructType Linear(string name, ConcreteType? parent = null)
    {
        var type = HandBuiltModel.Struct(name);
        type.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Linear };
        type.BaseType = parent;
        return type;
    }

    private static StructType Holding(StructType holder, MemberType held, SubstructuralDiscipline discipline = SubstructuralDiscipline.Linear)
    {
        holder.Modifiers = new MemberModifiers { Discipline = discipline };
        holder.FieldsList.Add(new Field("Held", held, OwnershipKind.Unrestricted, default) { DeclaringType = holder });
        return holder;
    }
}