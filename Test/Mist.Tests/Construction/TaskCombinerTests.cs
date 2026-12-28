using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Construction;

[Trait("Tier", "1")]
public sealed class TaskCombinerTests
{
    [Theory]
    [InlineData("WhenAll", true, true, true, "All")]
    [InlineData("WhenAny", true, true, false, "Any")]
    [InlineData("WhenAll", false, true, true, "None")]
    [InlineData("WhenAll", true, false, true, "None")]
    [InlineData("WhenAll", true, true, false, "None")]
    [InlineData("WhenAny", true, true, true, "None")]
    public void OnlyStandardCombinersWithTheDeclaredArrayContractAreMarked(string name, bool standard, bool tasks, bool results, string expected)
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
        var modifiers = new MemberModifiers { IsStatic = true, IsIntrinsic = true };

        Assert.Equal(Enum.Parse<TaskCombiner>(expected), MethodBuilder.Combiner(owner, name, modifiers, [new Parameter("tasks", input)], output));
    }
}