using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// A store of the whole of <c>this</c> in a struct's constructor ends each slot's old value as a store into that slot alone
/// would: a slot the constructor stored on every path is ended once, a sibling constructor it chains to or an initializer
/// counting as a store, one it has not yet stored ends nothing, and one stored on only some paths is the stand-in refusal a
/// field store gets, reported once at the whole store.
/// </summary>
[Trait("Tier", "2")]
public sealed class WholeStoreEndingTests
{
    private readonly LifetimeFragments f = new();

    [Theory]
    [InlineData("stores the slot first", 1, false)]
    [InlineData("stores nothing first", 0, false)]
    [InlineData("stores the slot on one branch", 0, true)]
    [InlineData("chains to a sibling constructor first", 1, false)]
    [InlineData("gives the slot an initializer", 1, false)]
    public void AWholeStoreEndsWhatTheConstructorStoredBeforeIt(string shape, int ended, bool refused)
    {
        var (constructor, whole) = Building(shape);

        Assert.Equal(ended, EndedValues.Whole(whole, constructor).Count);
        Assert.Equal(refused ? [(whole, "F")] : [], EndedValues.Unendable(constructor));
    }

    [Theory]
    [InlineData("stores the slot on one branch", true)]
    [InlineData("stores the slot first", false)]
    public void AWholeStoreTheBackendCannotEndIsReportedOnceAtTheWholeStore(string shape, bool refused)
    {
        var (constructor, whole) = Building(shape);
        var box = (StructType)constructor.DeclaringType!;

        var reported = f.Model.Analyze(new StaleTargetAnalyzer(), constructor.Body, [box, (MistType)box.FieldsList[0].Type], box, constructor);

        Assert.Equal(refused ? 1 : 0, reported.Count);
        Assert.All(reported, diagnostic => Assert.Equal("MIST0586", diagnostic.Number.Value));
        Assert.All(reported, diagnostic => Assert.Equal(whole.Node.Span.Start, Assert.IsType<SourceRange>(diagnostic.Location).Offset));
    }

    private (Constructor Constructor, AssignmentExpression Whole) Building(string shape)
    {
        var mark = f.RelevantStruct("Mark");
        var box = HandBuiltModel.Struct("SBox");
        box.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Linear };
        var slot = new Field("F", mark, OwnershipKind.Unrestricted, default) { DeclaringType = box };
        box.FieldsList.Add(slot);
        var whole = new AssignmentExpression(HandBuiltModel.Node(41), new ThisExpression(HandBuiltModel.Node(), box), new NewExpression(HandBuiltModel.Node(), box, [], null, [], []), box);
        Statement stored = Run(Store(slot, f.New(1, mark)));
        Statement[] body = shape switch
        {
            "stores the slot first" => [stored, Run(whole)],
            "stores the slot on one branch" => [f.If(HandBuiltModel.Block(stored)), Run(whole)],
            _ => [Run(whole)],
        };
        if(shape == "gives the slot an initializer")
        {
            slot.Initializer = f.New(2, mark);
        }

        var chain = shape == "chains to a sibling constructor first" ? ConstructorChainKind.This : ConstructorChainKind.None;
        var constructor = new Constructor("SBox", box, [], default) { DeclaringType = box, Body = HandBuiltModel.Block(body), DeclarationNode = HandBuiltModel.Node(), ChainKind = chain };
        box.ConstructorsList.Add(constructor);
        return (constructor, whole);
    }
}