using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// A store of the whole of <c>this</c> in a struct's constructor ends each slot's old value as a store into that slot alone
/// would: a slot the constructor stored on every path is ended once, one it has not yet stored ends nothing, and one stored
/// on only some paths is the stand-in refusal a field store gets.
/// </summary>
[Trait("Tier", "2")]
public sealed class WholeStoreEndingTests
{
    private readonly LifetimeFragments f = new();

    [Theory]
    [InlineData("stores the slot first", 1, false)]
    [InlineData("stores nothing first", 0, false)]
    [InlineData("stores the slot on one branch", 0, true)]
    public void AWholeStoreEndsWhatTheConstructorStoredBeforeIt(string shape, int ended, bool refused)
    {
        var (constructor, whole) = Building(shape);

        Assert.Equal(ended, EndedValues.Whole(whole, constructor).Count);
        Assert.Equal(refused ? [(whole, "F")] : [], EndedValues.Unendable(constructor));
        Assert.Equal(ended, EmittedMethod(constructor, constructor.DeclaringType).Split(".F.Drop();").Length - 1);
    }

    private (Constructor Constructor, AssignmentExpression Whole) Building(string shape)
    {
        var mark = f.RelevantStruct("Mark");
        var box = HandBuiltModel.Struct("SBox");
        box.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Linear };
        var slot = new Field("F", mark, OwnershipKind.Unrestricted, default) { DeclaringType = box };
        box.FieldsList.Add(slot);
        var whole = new AssignmentExpression(HandBuiltModel.Node(), new ThisExpression(HandBuiltModel.Node(), box), new NewExpression(HandBuiltModel.Node(), box, [], null, [], []), box);
        Statement stored = Run(Store(slot, f.New(1, mark)));
        Statement[] body = shape switch
        {
            "stores the slot first" => [stored, Run(whole)],
            "stores nothing first" => [Run(whole)],
            _ => [f.If(HandBuiltModel.Block(stored)), Run(whole)],
        };
        var constructor = new Constructor("SBox", box, [], default) { DeclaringType = box, Body = HandBuiltModel.Block(body), DeclarationNode = HandBuiltModel.Node() };
        box.ConstructorsList.Add(constructor);
        return (constructor, whole);
    }
}