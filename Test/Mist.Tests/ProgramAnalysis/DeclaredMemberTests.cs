using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class DeclaredMemberTests
{
    private static MemberModifiers Qualified => new() { Accessibility = Accessibility.Private };

    [Fact]
    public void ClassMemberKeepsTheBaseClosingThroughTwoLevels()
    {
        var root = Class("Root<>");
        var middle = Class("Middle<>");
        var parameter = new TypeParameter("T", 0, new(null), middle);
        middle.TypeParametersList.Add(parameter);
        middle.BaseType = new ConstructedType(root, [parameter]);
        var value = Struct("Value");
        var leaf = Class("Leaf", new ConstructedType(middle, [value]));

        var owner = Assert.IsType<ConstructedType>(MemberInheritance.DeclaringReceiver(leaf, root));

        Assert.Same(root, owner.Definition);
        Assert.Same(value, Assert.Single(owner.TypeArguments));
    }

    [Fact]
    public void QualifiedMembersAnswerNonGenericSlotsAheadOfPlainMembersAndDefaults()
    {
        var contract = new AbstractType("Counter", "Probe", null, null, null);
        var owner = Class("Clock");
        owner.BaseAbstractTypes.Add(contract);
        var value = Struct("Value");
        var tick = new Method("Tick", value, [], default) { DeclaringType = contract, Body = Block() };
        contract.MethodsList.Add(tick);
        owner.MethodsList.Add(new Method("Tick", value, [], default) { DeclaringType = owner });
        var answer = new Method("Tick", value, [], Qualified) { DeclaringType = owner, ImplementedClosing = contract };
        owner.MethodsList.Add(answer);
        var count = new Property("Count", value, default) { DeclaringType = contract, Getter = new() };
        var label = new Property("Label", value, default) { DeclaringType = contract, Getter = new(), Setter = new() };
        contract.PropertiesList.AddRange([count, label]);
        var getter = new Property("Count", value, Qualified) { DeclaringType = owner, ImplementedClosing = contract, Getter = new() };
        var pair = new Property("Label", value, Qualified) { DeclaringType = owner, ImplementedClosing = contract, Getter = new(), Setter = new() };
        owner.PropertiesList.AddRange([getter, pair]);

        var answers = MemberInheritance.Answers(CloneDerivation.Empty, owner, []).ToDictionary(item => item.Slot, item => item.Target);

        Assert.Same(answer, answers[tick]);
        Assert.Same(getter, answers[count]);
        Assert.Same(pair, answers[label]);
    }

    [Fact]
    public void OneQualifiedAnswerLeavesTheOtherClosingItsDefault()
    {
        var contract = new AbstractType("Label<>", "Probe", null, null, null);
        contract.TypeParametersList.Add(new TypeParameter("T", 0, new(null), contract));
        var owner = Class("Both");
        var left = new ConstructedType(contract, [Class("Left")]);
        var right = new ConstructedType(contract, [Class("Right")]);
        owner.BaseAbstractTypes.AddRange([left, right]);
        var slot = new Method("Name", owner, [], default) { DeclaringType = contract, Body = Block() };
        var answer = new Method("Name", owner, [], Qualified) { DeclaringType = owner, ImplementedClosing = right };
        contract.MethodsList.Add(slot);
        owner.MethodsList.Add(answer);

        var answers = MemberInheritance.Answers(CloneDerivation.Empty, owner, []).ToList();

        Assert.Same(slot, answers.Single(item => item.Closing == left).Target);
        Assert.Same(answer, answers.Single(item => item.Closing == right).Target);
    }

    [Fact]
    public void StorageCopyUsesTheClosedFieldTypeAndOmitsStaticFields()
    {
        var source = Class("Box<>");
        var parameter = new TypeParameter("T", 0, new(null), source);
        source.TypeParametersList.Add(parameter);
        source.FieldsList.Add(new Field("Total", source, default, new MemberModifiers { IsStatic = true }));
        var field = new Field("Value", parameter, default, default);
        source.FieldsList.Add(field);
        var held = Class("Item");
        var copy = Class("ItemBox");
        var target = new Field("Value", held, default, default);
        copy.FieldsList.Add(target);

        var pair = Assert.Single(CloneConversions.Fields(new ConstructedType(source, [held]), copy)!);

        Assert.Same(field, pair.From);
        Assert.Same(target, pair.To);
        Assert.Same(held, pair.Type);
    }

    [Fact]
    public void WideningStorageInstallsLiteralSlotsOnlyInTheSameStruct()
    {
        var number = Struct("Int32");
        var cell = Struct("Cell<>");
        var slot = new TypeParameter("N", 0, new(null), cell) { IsDependent = true, Domain = number };
        cell.TypeParametersList.Add(slot);
        var literal = new ConstructedType(cell, [new LiftedType(number, 4L)]);
        var varying = new ConstructedType(cell, [new UnknownValueType(number)]);

        Assert.True(CloneConversions.WidensStorage(literal, varying));
        Assert.False(CloneConversions.WidensStorage(varying, literal));
        Assert.False(CloneConversions.WidensStorage(literal, new ConstructedType(cell, [new LiftedType(number, 5L)])));
        Assert.False(CloneConversions.WidensStorage(literal, new ConstructedType(Struct("Other<>"), varying.TypeArguments)));
    }

    [Fact]
    public void StorageCopyPairsOnlyMatchingInstanceBackingSlots()
    {
        var source = Class("Box");
        var target = Class("Copy");
        var held = Struct("Item");
        var read = new Property("Value", held, default) { Getter = new() { IsAuto = true } };
        var write = new Property("Value", held, default) { Getter = new() { IsAuto = true } };
        source.PropertiesList.Add(read);
        source.PropertiesList.Add(new Property("Total", held, new MemberModifiers { IsStatic = true }) { Getter = new() { IsAuto = true } });
        target.PropertiesList.Add(write);

        var pair = Assert.Single(CloneConversions.Fields(source, target)!);

        Assert.Same(read, pair.From);
        Assert.Same(write, pair.To);
        Assert.Same(held, pair.Type);
        target.PropertiesList.Clear();
        target.FieldsList.Add(new Field("Value", held, default, default));
        Assert.Null(CloneConversions.Fields(source, target));
    }

    [Fact]
    public void AutomaticPropertyStorageCannotBeSkippedByAFieldCopy()
    {
        var owner = Class("Box");
        owner.PropertiesList.Add(new Property("Value", owner, default) { Getter = new() { IsAuto = true } });

        Assert.Null(CloneConversions.Fields(owner, Class("Copy")));
    }
}