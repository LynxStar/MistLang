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

    private IDisposable Names()
    {
        return OverloadNames.Enter([contract.MethodsList, structure.MethodsList], [contract, structure]);
    }
}