using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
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

        Assert.Equal([(inherited, false)], PurityJudge.Drops(type, awaitable: false));
        Assert.True(LocalLifetimes.IsTracked(type));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void ADropDeclaredOnTheTypeHidesTheOneItInherits()
    {
        var derived = (ConcreteType)f.Inheriting(isStruct: true);
        var own = new Method("Drop", f.Void, [], default) { DeclaringType = derived };
        derived.MethodsList.Add(own);

        Assert.Equal([(own, false)], PurityJudge.Drops(derived, awaitable: false));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void ACycleOfBasesInheritsNoDrop()
    {
        var first = Linear("First");
        first.BaseType = Linear("Second", first);

        Assert.Empty(PurityJudge.Drops(first, awaitable: false));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false)]
    [InlineData(true)]
    public void ADiscardedTemporaryEndsWhereItsDropIsInherited(bool isStruct)
    {
        var made = Made(f.Inheriting(isStruct));

        var plan = LocalLifetimes.Plan(HandBuiltModel.Block(Run(made)));

        Assert.True(plan.EndsAtStatement(made));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AValueAssignedAfterAMoveIsReleasedWhereItsDropIsInherited()
    {
        var type = f.Inheriting(isStruct: true);
        var local = f.Local("d", type);
        var assignment = Assign(local, Made(type));

        var plan = LocalLifetimes.Plan(HandBuiltModel.Block(Declare(local, Made(type)), Run(f.Call(Taking(type), Ref(local))), Run(assignment)));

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

        var plan = LocalLifetimes.Plan(HandBuiltModel.Block(Run(store)));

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

        var plan = LocalLifetimes.Plan(constructor.Body, constructor);

        Assert.Empty(DropInsertion.ReleasedParameters(constructor, constructor.Body, plan));
    }

    private Method Taking(MemberType type)
    {
        return new Method("Take", f.Void, [Owned("t", type)], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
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