using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class PuritySlotContextTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ASlotsInferredPromiseUsesTheClosedInputsOfItsInheritedImplementation(bool sameInput)
    {
        var model = new HandBuiltModel();
        var integer = model.Type("Int32");
        var contract = new AbstractType("Reader<>", "Probe", new Scope(null), null, null);
        var slotInput = new TypeParameter("T", 0, contract.Scope, contract);
        contract.TypeParametersList.Add(slotInput);
        var slot = new Method("Read", integer, [], DeclarationFragments.Public) { DeclaringType = contract };
        slot.ContextBindingsList.Add(new ContextBinding(slotInput, "value"));
        contract.MethodsList.Add(slot);

        var parent = HandBuiltModel.Class("Base<>");
        var fillerInput = new TypeParameter("U", 0, parent.Scope, parent);
        parent.TypeParametersList.Add(fillerInput);
        var filler = new Method("Read", integer, [], DeclarationFragments.Public with { IsPure = true }) { DeclaringType = parent };
        filler.ContextBindingsList.Add(new ContextBinding(fillerInput, "value"));
        parent.MethodsList.Add(filler);
        var child = HandBuiltModel.Class("Child", new ConstructedType(parent, [integer]));
        child.BaseAbstractTypes.Add(new ConstructedType(contract, [sameInput ? integer : model.Type("String")]));
        var inference = new PurityInference(new FlowGraphs(), new AnalysisScope([contract, parent, child], [], [], []), model.Interner);

        var promise = inference.Of(slot);

        Assert.True(promise.Readonly);
        Assert.Equal(sameInput, promise.Pure);
    }
}