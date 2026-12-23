using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class UnreachedDispatchEmissionTests
{
    private const string Throws = " => throw new System.Diagnostics.UnreachableException();";

    private readonly LifetimeFragments f = new();

    private readonly StructType counted = HandBuiltModel.Struct("Counted");

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OnlyARefStructAnswersTheConstructionOverloadOfEachSlotItReaches(bool isRef)
    {
        var wider = Contract("IWider", "Count");
        var contract = Contract("ICounts", "More");
        contract.BaseAbstractTypes.Add(wider);
        var structure = Structure(isRef);
        structure.BaseAbstractTypes.Add(contract);

        var written = Emitted(structure, wider, contract);

        var overload = "(MistConstruction.Call ǀconstructionCall, ref Probe.Counted n, ref MistConstruction.State ǀconstruction_n)" + Throws;
        Assert.Equal(isRef, written.Contains("int Probe.ICounts.More" + overload, StringComparison.Ordinal));
        Assert.Equal(isRef, written.Contains("int Probe.IWider.Count" + overload, StringComparison.Ordinal));
        Assert.Equal(isRef ? 2 : 0, written.Split(Throws).Length - 1);
    }

    [Fact]
    public void ARefStructAnswersTheConstructionOverloadOfASlotItTakesThroughAWithBlock()
    {
        var contract = Contract("ICounts", "Count");
        var structure = Structure(isRef: true);
        structure.ConformancesList.Add(new ConformanceDeclaration(structure, contract, "Fixture", [], [], HandBuiltModel.Node()));

        Assert.Contains("int Probe.ICounts.Count(MistConstruction.Call ", Emitted(structure, contract));
    }

    [Fact]
    public void ARefStructDoesNotAnswerTheCloneContractItsBaseListLeavesOut()
    {
        var contract = Contract("ICounts", "Count");
        var structure = Structure(isRef: true);
        structure.BaseAbstractTypes.Add(contract);
        structure.DerivedCloneConformance = contract;

        Assert.DoesNotContain(Throws, Emitted(structure, contract));
    }

    private string Emitted(StructType structure, params AbstractType[] contracts)
    {
        counted.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant };
        counted.MethodsList.Add(new Method("Drop", f.Void, [], default) { DeclaringType = counted });
        f.AddSourceTypes([counted, structure, .. contracts]);
        var writer = new CSharpWriter();
        using var construction = ConstructionLowering.Enter();
        ConstructionLowering.DiscoverCalls(f.Model.Model);

        TypeEmitter.EmitTypeBody(structure, new ConstraintClosureMap(), new VariadicUseRegistry(), writer, new DiagnosticBag());

        return writer.ToString();
    }

    private AbstractType Contract(string name, string slot)
    {
        var contract = new AbstractType(name, "Probe", null, null, null);
        var byReference = new ParameterModifier(IsReadonly: false, IsRef: true, OwnershipKind.Unrestricted);
        contract.MethodsList.Add(new Method(slot, f.Int32, [new Parameter("n", counted, byReference)], DeclarationFragments.Public) { DeclaringType = contract });
        return contract;
    }

    private static StructType Structure(bool isRef)
    {
        var structure = HandBuiltModel.Struct("Value");
        structure.Modifiers = new MemberModifiers { IsRef = isRef };
        return structure;
    }
}