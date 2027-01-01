using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class MemberInheritanceTests
{
    private readonly HandBuiltModel model = new();
    private readonly StructType root = Struct("Root");
    private readonly StructType leaf = Struct("Leaf");
    private readonly AbstractType contract = new("IRead", "Probe", null, null, null);

    [Fact]
    public void OnlyInstanceMembersOtherThanConstructorsCarryOver()
    {
        var shared = new MemberModifiers { IsStatic = true };
        Assert.True(MemberInheritance.Inherited(new Method("Read", root, [], default)));
        Assert.True(MemberInheritance.Inherited(new Field("Item", root, default, default)));
        Assert.False(MemberInheritance.Inherited(new Method("Read", root, [], shared)));
        Assert.False(MemberInheritance.Inherited(new Field("Item", root, default, shared)));
        Assert.False(MemberInheritance.Inherited(new Constructor("Root", root, [], default)));
    }

    [Fact]
    public void ALocalAnswerWinsOnlyForTheSameSlot()
    {
        var first = new Method("Read", root, [], default);
        var second = new Method("Read", root, [], default);
        var current = new[] { (Slot: first, Value: 3) };
        var inherited = new[] { (Slot: first, Value: 1), (Slot: second, Value: 2) };

        Assert.Equal([3, 2], MemberInheritance.Preferred(current, inherited, item => item.Slot).Select(item => item.Value));
    }

    [Fact]
    public void ADefaultKeepsItsFirstWriterAcrossAReplacement()
    {
        var slot = new Method("Read", root, [], default) { DeclaringType = contract, Body = Block() };
        var middle = Struct("Middle");
        var writer = MemberInheritance.Writer(leaf, contract, slot, [(middle, []), (root, [slot])]);

        Assert.Same(root, writer);
    }

    [Fact]
    public void TheClosedAncestorSuppliesItsOwnBodyBindings()
    {
        var closed = new ConstructedType(root, [model.Type("Int32")]);
        var method = new Method("Read", root, [], default) { DeclaringType = root };

        Assert.Same(closed, MemberInheritance.Writer(leaf, root, method, [(closed, [])]));
    }

    [Fact]
    public void MappingsFollowTheContractThroughADiamondOnce()
    {
        var child = new AbstractType("IChild", "Probe", null, null, null);
        child.BaseAbstractTypes.Add(contract);
        var read = new Method("Read", root, [], default) { DeclaringType = contract, Body = Block() };
        var item = new Property("Item", root, default) { DeclaringType = contract };
        contract.MethodsList.Add(read);
        contract.PropertiesList.Add(item);
        var method = new Method("Get", root, [], default) { DeclaringType = leaf };
        var property = new Property("Value", root, default) { DeclaringType = leaf };
        leaf.ConformancesList.Add(new ConformanceDeclaration(leaf, child, "Probe",
            [new MethodMapping(method, read, contract), new PropertyMapping(property, item, contract)], [], Node()));

        var answers = MemberInheritance.Answers(CloneDerivation.Empty, leaf, [contract]);

        Assert.Collection(answers, answer => Assert.Same(method, answer.Target), answer => Assert.Same(property, answer.Target));
    }

    [Fact]
    public void SubstitutionSelectsAFillerOrLeavesTheDefaultAndAMissingSlot()
    {
        var number = model.Type("Int32");
        var parameter = new TypeParameter("T", 0, new(null), root);
        root.TypeParametersList.Add(parameter);
        var slot = new Method("Read", number, [new Parameter("n", number)], default) { DeclaringType = contract, Body = Block() };
        var required = new Method("Other", number, [], default) { DeclaringType = contract };
        contract.MethodsList.AddRange([slot, required]);
        var filler = new Method("Read", number, [new Parameter("n", parameter)], default) { DeclaringType = root };
        root.MethodsList.Add(filler);

        var first = MemberInheritance.Answers(CloneDerivation.Empty, new ConstructedType(root, [number]), [contract]);
        var other = MemberInheritance.Answers(CloneDerivation.Empty, new ConstructedType(root, [leaf]), [contract]);

        Assert.Same(filler, first.First().Target);
        Assert.Collection(other, answer => Assert.Same(slot, answer.Target), answer => Assert.Null(answer.Target));
    }

    [Fact]
    public void OnlyARuntimeClosingRequiresAValueReader()
    {
        var number = model.Type("Int32");
        var slot = new TypeParameter("N", 0, new(null), contract) { IsDependent = true, Domain = number };
        contract.TypeParametersList.Add(slot);
        var runtime = new ConstructedType(contract, [new UnknownValueType(number)]);
        var literal = new ConstructedType(contract, [new LiftedType(number, 7L)]);

        var answer = Assert.Single(MemberInheritance.Answers(CloneDerivation.Empty, leaf, [literal, runtime]));

        Assert.Same(runtime, answer.Closing);
        Assert.Same(slot, answer.Slot);
        Assert.Same(slot, answer.Target);
    }
}