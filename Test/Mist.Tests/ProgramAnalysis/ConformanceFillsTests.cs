using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

public sealed class ConformanceFillsTests
{
    [Fact]
    [Trait("Tier", "2")]
    public void PropertyAnswersReturnsBothKindsOfAccessorBearingMembers()
    {
        var f = new NativeSlotFragments();
        var contract = new AbstractType("IShape", "Probe", new Scope(null), null, null);
        var concrete = f.Source("Shape", null);
        concrete.BaseAbstractTypes.Add(contract);
        var slot = f.MemberProperty(contract, "Name", f.Text, settable: true);
        var property = f.MemberProperty(concrete, "Name", f.Text, settable: true);
        var slotIndexer = new Indexer(f.Text, [new Parameter("i", f.Int)], DeclarationFragments.Public)
        {
            Getter = new PropertyAccessor(),
            DeclaringType = contract,
        };
        var indexer = new Indexer(f.Text, [new Parameter("i", f.Int)], DeclarationFragments.Public)
        {
            Getter = new PropertyAccessor(),
            DeclaringType = concrete,
        };
        contract.IndexersList.Add(slotIndexer);
        concrete.IndexersList.Add(indexer);
        _ = f.MemberProperty(contract, "Missing", f.Text, settable: false);

        Assert.Equal([(contract, new SlotMember(slot), new SlotMember(property)), (contract, new SlotMember(slotIndexer), new SlotMember(indexer))],
            new ConformanceFills(CloneDerivation.Empty, concrete, f.Built.Interner).Properties().Select(pair => (pair.Abstract, pair.Fill.Slot, pair.Fill.Filler)));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AnInheritedMethodCarriesBothClosingsThroughTheSlot()
    {
        var f = new NativeSlotFragments();
        var contract = new AbstractType("IRead<>", "Probe", new Scope(null), null, null);
        var result = new TypeParameter("T", 0, contract.Scope, contract);
        contract.TypeParametersList.Add(result);
        var slot = f.Member(contract, "Read", result);
        var parent = f.Source("Base<>", null);
        var source = new TypeParameter("U", 0, parent.Scope, parent);
        parent.TypeParametersList.Add(source);
        var method = f.Member(parent, "Read", source);
        var interner = f.Built.Interner;
        var concrete = f.Source("Reader", interner.GetOrCreateConstructedType(parent, [f.Text]));
        concrete.BaseAbstractTypes.Add(interner.GetOrCreateConstructedType(contract, [f.Text]));

        var fills = new ConformanceFills(CloneDerivation.Empty, concrete, interner);
        var answer = Assert.Single(fills.Methods()).Answer;

        Assert.Same(method, answer.Member);
        Assert.Same(f.Text, answer.Source.Apply(source, interner));
        Assert.Same(f.Text, answer.Target.Apply(result, interner));
        Assert.Same(answer, Assert.Single(fills.Through(contract)).PossibleMethod(slot));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AmbiguityLeavesTheFirstPossibleCallButNoContractAnswer()
    {
        var f = new NativeSlotFragments();
        var contract = new AbstractType("IRun", "Probe", new Scope(null), null, null);
        var slot = f.Member(contract, "Run", f.Void);
        var concrete = f.Source("Runner", null);
        concrete.BaseAbstractTypes.Add(contract);
        var first = f.Member(concrete, "Run", f.Void);
        first.ConstraintOverloadName = "Run0";
        f.Member(concrete, "Run", f.Void).ConstraintOverloadName = "Run1";

        var fills = new ConformanceFills(CloneDerivation.Empty, concrete, f.Built.Interner);
        Assert.Empty(fills.Methods());
        var slots = Assert.Single(fills.Bases);
        Assert.True(slots.IsAmbiguous(slot));
        var possible = Assert.IsType<ConformanceAnswers.MethodAnswer>(slots.PossibleMethod(slot));
        Assert.Same(first, possible.Member);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AQualifiedGetterDoesNotHideTheOrdinarySetterFromPossibleCalls()
    {
        var f = new NativeSlotFragments();
        var contract = new AbstractType("ICell", "Probe", new Scope(null), null, null);
        var slot = f.MemberProperty(contract, "Value", f.Int, settable: true);
        var concrete = f.Source("Cell", null);
        concrete.BaseAbstractTypes.Add(contract);
        var ordinary = f.MemberProperty(concrete, "Value", f.Int, settable: true);
        var qualified = new Property("Value", f.Int, default)
        {
            DeclaringType = concrete,
            ImplementedClosing = contract,
            Getter = new PropertyAccessor(),
        };
        concrete.PropertiesList.Add(qualified);

        var fills = new ConformanceFills(CloneDerivation.Empty, concrete, f.Built.Interner);
        var selected = Assert.Single(fills.Properties()).Fill;
        Assert.Equal(SlotDispatch.Qualified, selected.Dispatch);
        Assert.Same(qualified.Getter, Assert.Single(selected.Accessors()).Answer);
        Assert.Same(ordinary.Setter, Assert.Single(fills.Bases).PossibleAccessor(slot, null, setter: true));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AGetterOnlyMappingDoesNotExposeTheImplementingSetter()
    {
        var f = new NativeSlotFragments();
        var contract = new AbstractType("IRead", "Probe", new Scope(null), null, null);
        var slot = f.MemberProperty(contract, "Value", f.Int, settable: false);
        var concrete = f.Source("Reader", null);
        var mapped = f.MemberProperty(concrete, "Count", f.Int, settable: true);
        concrete.ConformancesList.Add(new ConformanceDeclaration(concrete, contract, "Probe",
            [new PropertyMapping(mapped, slot, contract)], [], HandBuiltModel.Node()));

        var fills = new ConformanceFills(CloneDerivation.Empty, concrete, f.Built.Interner);
        var answer = Assert.Single(fills.Properties()).Fill;
        Assert.Equal(SlotDispatch.Mapped, answer.Dispatch);
        Assert.Same(mapped.Getter, answer.Getter);
        Assert.Null(answer.Setter);
        Assert.Same(mapped.Getter, Assert.Single(fills.Accessors()).Answer);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AStaticSetterWithItsOwnBodyDoesNotDispatchToTheFiller()
    {
        var type = new HandBuiltModel().Type("Int32");
        var modifiers = new MemberModifiers { IsStatic = true };
        var slot = new Property("Count", type, modifiers)
        {
            Getter = new PropertyAccessor { IsClrStaticInterfaceSlot = true },
            Setter = new PropertyAccessor { HasNativeBody = true },
        };
        var member = new Property("Count", type, modifiers) { Getter = new PropertyAccessor(), Setter = new PropertyAccessor() };
        var fill = new SlotFill(new(slot), new(member), TypeSubstitution.Empty, TypeSubstitution.Empty, SlotDispatch.StaticInterface);

        var pair = Assert.Single(fill.Accessors());
        Assert.Same(slot.Getter, pair.Slot);
        Assert.Same(member.Getter, pair.Answer);
    }
}