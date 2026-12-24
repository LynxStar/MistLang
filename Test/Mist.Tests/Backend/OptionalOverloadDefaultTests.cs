using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class OptionalOverloadDefaultTests
{
    private readonly DeclarationFragments fragment = new();
    private readonly AbstractType contract;
    private readonly StructType structure;
    private readonly Method required;
    private readonly Method optional;

    public OptionalOverloadDefaultTests()
    {
        contract = fragment.Abstract("ITake");
        structure = fragment.Struct("Value");
        structure.BaseAbstractTypes.Add(contract);
        required = QualifiedFixture.Default(contract, "Take", Text);
        required.ParametersList.Add(new Parameter("value", Text));
        optional = QualifiedFixture.Default(contract, "Take", Text);
        optional.ParametersList.Add(new Parameter("value", SizedSequenceTypes.OptionalOf(Text)));
    }

    private ClassType Text => fragment.Built.Type("String");

    [Fact]
    public void DefaultsApartOnlyInAnOptionalReference_AreBothRestatedOnTheStruct()
    {
        using var names = Names();

        var restated = DefaultMemberDuplication.For(structure, structure.MethodsList);

        Assert.Equal([required, optional], restated.Select(entry => entry.Method));
        Assert.All(restated, entry => Assert.False(entry.Explicit));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AStructsOwnOverload_LeavesTheOtherDefaultCallableAndIsCalledByItsOwnNameFromOne(bool ownsOptional)
    {
        var (answered, other) = ownsOptional ? (optional, required) : (required, optional);
        var own = DeclarationFragments.Method(structure, "Take", Text);
        own.ParametersList.Add(new Parameter("value", answered.ParametersList[0].Type));
        var caller = QualifiedFixture.Default(contract, "Both", Text);
        using var names = Names();

        var restated = DefaultMemberDuplication.For(structure, structure.MethodsList);

        Assert.Equal([other, caller], restated.Select(entry => entry.Method));
        Assert.All(restated, entry => Assert.False(entry.Explicit));
        using var restating = QualifiedCall.Restating(structure, caller, []);
        Assert.Equal("Take", QualifiedCall.Name(structure, answered));
    }

    private IDisposable Names()
    {
        return OverloadNames.Enter([contract.MethodsList, structure.MethodsList], [contract, structure]);
    }
}