using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Construction;

[Trait("Tier", "1")]
public sealed class TaskCombinerTests
{
    [Theory]
    [InlineData("WhenAll", true, true, true, "All")]
    [InlineData("WhenAll", true, true, true, "None", "generic")]
    [InlineData("WhenAll", true, true, true, "None", "instance")]
    [InlineData("WhenAll", true, true, true, "None", "declared in Mist")]
    [InlineData("WhenAll", true, true, true, "None", "returned by ref")]
    [InlineData("WhenAll", true, true, true, "None", "taken by ref")]
    [InlineData("WhenAll", true, true, true, "None", "two inputs")]
    [InlineData("When", true, true, true, "None")]
    [InlineData("WhenAny", true, true, false, "Any")]
    [InlineData("WhenAll", false, true, true, "None")]
    [InlineData("WhenAll", true, false, true, "None")]
    [InlineData("WhenAll", true, true, false, "None")]
    [InlineData("WhenAny", true, true, true, "None")]
    public void OnlyStandardCombinersWithTheDeclaredArrayContractAreMarked(string name, bool standard, bool tasks, bool results, string expected, string shape = "")
    {
        var owner = new ClassType("Task<>", "Standard", new Scope(null), null, null)
        {
            Assembly = new MistAssembly("Standard", standard ? MistAssemblyKind.Standard : MistAssemblyKind.Self),
        };
        var element = new TypeParameter("T", 0, owner.Scope, owner);
        owner.TypeParametersList.Add(element);
        var array = new ClassType("Array<,>", "Standard", new Scope(null), null, null);
        var length = new UnknownValueType(new StructType("Int32", "Standard", new Scope(null), null, null));
        var input = new ConstructedType(array, [tasks ? new ConstructedType(owner, [element]) : element, length]);
        var output = new ConstructedType(owner, [results ? new ConstructedType(array, [element, length]) : element]);
        var modifiers = new MemberModifiers { IsStatic = shape != "instance", IsIntrinsic = shape != "declared in Mist", IsRef = shape == "returned by ref" };
        var tasksInput = new Parameter("tasks", input, new ParameterModifier(false, shape == "taken by ref", OwnershipKind.Unrestricted));
        List<Parameter> parameters = shape == "two inputs" ? [tasksInput, tasksInput] : [tasksInput];

        Assert.Equal(Enum.Parse<TaskCombiner>(expected), TaskCombiners.Classify(owner, name, modifiers, shape == "generic" ? 1 : 0, parameters, output, MethodReturnFacts.Instance));
    }
}