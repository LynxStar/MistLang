using Mist.ProgramAnalysis;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class WrittenAnswersTests
{
    private readonly DeclarationFragments fragment = new();
    private readonly AbstractType contract;
    private readonly StructType root;
    private readonly StructType middle;
    private readonly StructType leaf;
    private readonly Method label;

    public WrittenAnswersTests()
    {
        contract = fragment.Abstract("IHold");
        label = new Method("Label", Integer, [], DeclarationFragments.Public) { DeclaringType = contract, Body = HandBuiltModel.Block() };
        contract.MethodsList.Add(label);
        root = fragment.Struct("Root");
        root.BaseAbstractTypes.Add(contract);
        middle = fragment.Struct("Middle");
        middle.BaseType = root;
        leaf = fragment.Struct("Leaf");
        leaf.BaseType = middle;
    }

    private MistType Integer => fragment.Built.Type("Int32");

    [Theory]
    [InlineData("a member")]
    [InlineData("a mapping")]
    public void ABodyTheBaseWrote_KeepsTheDefaultWhereADerivedStructAnswersTheSlot(string answer)
    {
        var own = Answer(leaf, answer);

        Assert.Same(label, WrittenAnswers.At(leaf, root, contract, label)!.Member);
        Assert.Same(label, WrittenAnswers.At(leaf, middle, contract, label)!.Member);
        Assert.True(WrittenAnswers.IsDefault(leaf, root, contract, label));
        Assert.Same(own, WrittenAnswers.At(leaf, writer: null, contract, label)!.Member);
        Assert.Same(answer == "a member" ? own : label, WrittenAnswers.At(leaf, leaf, contract, label)!.Member);
        Assert.False(WrittenAnswers.IsDefault(leaf, writer: null, contract, label));
    }

    [Fact]
    public void ABodyAStructWrote_RunsTheMemberThatStructOrItsBaseHas()
    {
        var own = Answer(middle, "a member");

        Assert.Same(label, WrittenAnswers.At(leaf, root, contract, label)!.Member);
        Assert.Same(own, WrittenAnswers.At(leaf, middle, contract, label)!.Member);
        Assert.Same(own, WrittenAnswers.At(leaf, writer: null, contract, label)!.Member);
    }

    [Fact]
    public void AMapping_AnswersTheClosingAndLeavesTheDefaultToANameInTheBodyOfTheStructThatMapsIt()
    {
        var own = Answer(middle, "a mapping");

        Assert.Same(label, WrittenAnswers.At(leaf, middle, contract, label)!.Member);
        Assert.True(WrittenAnswers.IsDefault(leaf, middle, contract, label));
        Assert.Same(own, WrittenAnswers.At(leaf, writer: null, contract, label)!.Member);
        Assert.Same(own, WrittenAnswers.At(middle, writer: null, contract, label)!.Member);
    }

    [Fact]
    public void ASlotWithoutADefault_IsAnsweredByTheWritersMemberOrNotAtAll()
    {
        var slot = DeclarationFragments.Method(contract, "Step", Integer);
        var own = DeclarationFragments.Method(middle, "Step", Integer);

        Assert.Null(WrittenAnswers.At(leaf, root, contract, slot));
        Assert.Same(own, WrittenAnswers.At(leaf, middle, contract, slot)!.Member);
        Assert.False(WrittenAnswers.IsDefault(leaf, middle, contract, slot));
    }

    [Fact]
    public void AMappingOfASlotWithoutADefault_AnswersTheBodiesOfTheStructThatMapsIt()
    {
        var slot = DeclarationFragments.Method(contract, "Step", Integer);
        var own = DeclarationFragments.Method(middle, "Own", Integer);
        middle.ConformancesList.Add(new ConformanceDeclaration(middle, contract, "Probe", [new MethodMapping(own, slot, contract)], [], HandBuiltModel.Node()));

        Assert.Same(own, WrittenAnswers.At(leaf, middle, contract, slot)!.Member);
        Assert.Null(WrittenAnswers.At(leaf, root, contract, slot));
    }

    [Fact]
    public void AGenericBase_IsSeenAsTheDerivedStructClosesIt()
    {
        var generic = fragment.Struct("Box");
        _ = DeclarationFragments.Parameter(generic, generic.Scope, "T");
        leaf.BaseType = new ConstructedType(generic, [Integer]);

        Assert.True(ContextKeys.Same(leaf.BaseType, WrittenAnswers.Seen(leaf, generic)));
        Assert.Same(leaf, WrittenAnswers.Seen(leaf, writer: null));
        Assert.Same(leaf, WrittenAnswers.Seen(leaf, root));
    }

    private Method Answer(StructType type, string with)
    {
        var own = DeclarationFragments.Method(type, with == "a member" ? "Label" : "Own", Integer);
        if(with == "a mapping")
        {
            type.ConformancesList.Add(new ConformanceDeclaration(type, contract, "Probe", [new MethodMapping(own, label, contract)], [], HandBuiltModel.Node()));
        }

        return own;
    }
}