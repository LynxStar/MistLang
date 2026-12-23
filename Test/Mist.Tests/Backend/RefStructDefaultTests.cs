using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class RefStructDefaultTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OnlyARefStructAnswersEachClosingOfASplitDefaultItself(bool isRef)
    {
        var shape = new QualifiedFixture();
        _ = QualifiedFixture.Default(shape.Contract, "Twice", shape.Integer);
        _ = shape.Contract.MethodsList.Remove(shape.Slot);
        var structure = Structure(isRef, shape.OfInt, shape.OfText);

        var restated = DefaultMemberDuplication.For(structure, structure.MethodsList);

        Assert.Equal(isRef ? [shape.OfInt, shape.OfText] : [], restated.Select(entry => entry.Closing));
        Assert.All(restated, entry => Assert.True(entry is { GeneratedName: not null, AnswersClosing: true }));
    }

    [Fact]
    public void ADefaultThatCompetesWithAnotherIsAnsweredByARefStructItself()
    {
        var fragment = new DeclarationFragments();
        var integer = fragment.Built.Type("Int32");
        var first = fragment.Abstract("IFirst");
        var second = fragment.Abstract("ISecond");
        _ = QualifiedFixture.Default(first, "Read", integer);
        _ = QualifiedFixture.Default(second, "Read", integer);
        var structure = Structure(isRef: true, first, second);

        var restated = DefaultMemberDuplication.For(structure, structure.MethodsList);

        Assert.Equal([first, second], restated.Select(entry => entry.Closing));
        Assert.All(restated, entry => Assert.True(entry is { GeneratedName: not null, AnswersClosing: true }));
    }

    private static StructType Structure(bool isRef, params MistType[] contracts)
    {
        var structure = new StructType("Value", "Probe", null, null, null) { Modifiers = new MemberModifiers { IsRef = isRef } };
        structure.BaseAbstractTypes.AddRange(contracts);
        return structure;
    }
}