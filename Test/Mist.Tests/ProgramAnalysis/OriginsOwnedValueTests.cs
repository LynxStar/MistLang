using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class OriginsOwnedValueTests
{
    private readonly HandBuiltModel model = new();

    [Fact]
    public void AReplaceOfAnOwnedValueYieldsAValueTheScopeOwns()
    {
        var engine = HandBuiltModel.OwnedClass("Engine");
        engine.FieldsList.Add(new Field("Rpm", model.Type("Int32"), OwnershipKind.Unrestricted, default) { DeclaringType = engine });
        var slot = Parameter("e", engine, new ParameterModifier(IsReadonly: false, IsRef: true, OwnershipKind.Borrowed));
        var replace = new ReplaceExpression(HandBuiltModel.Node(), Read(slot), new NewExpression(HandBuiltModel.Node(), engine, [], null, [], []), engine);
        var origins = new Origins(new FlowGraphs(), HandBuiltModel.Block(new ExpressionStatement(replace)), null, ScopeKind.Readonly);

        Assert.NotEqual(Origin.Own, origins.Of(replace.Slot));
        Assert.Equal(Origin.Own, origins.Of(replace));
    }

    [Theory]
    [InlineData(true, "Own")]
    [InlineData(false, "External")]
    public void ACopyOfAnOwnedStructsFieldsIsAConstruction(bool copiesOwnedFields, string expected)
    {
        var view = HandBuiltModel.Struct("View");
        view.Modifiers = new MemberModifiers { IsRef = true };
        var source = Parameter("v", view, default);
        var copy = new CloneExpression(HandBuiltModel.Node(), Read(source), copiesOwnedFields);
        var origins = new Origins(new FlowGraphs(), HandBuiltModel.Block(new ExpressionStatement(copy)), null, ScopeKind.Readonly);

        Assert.Equal(Enum.Parse<Origin>(expected), origins.Of(copy));
    }

    [Theory]
    [InlineData(SubstructuralDiscipline.Linear, OwnershipKind.Borrowed, "External")]
    [InlineData(SubstructuralDiscipline.Affine, OwnershipKind.Borrowed, "External")]
    [InlineData(SubstructuralDiscipline.None, OwnershipKind.Borrowed, "Own")]
    [InlineData(SubstructuralDiscipline.Linear, OwnershipKind.Unrestricted, "Own")]
    public void AStructParameterLentByItsLocationIsAnInputTheScopeDoesNotOwn(SubstructuralDiscipline discipline, OwnershipKind ownership, string expected)
    {
        var handle = HandBuiltModel.Struct("Handle");
        handle.Modifiers = new MemberModifiers { Discipline = discipline };
        var lent = Parameter("h", handle, new ParameterModifier(IsReadonly: false, IsRef: false, ownership));
        var origins = new Origins(new FlowGraphs(), HandBuiltModel.Block(new ExpressionStatement(Read(lent))), null, ScopeKind.Pure);

        Assert.Equal(Enum.Parse<Origin>(expected), origins.Of(Read(lent)));
    }

    private static LocalVariable Parameter(string name, MistType type, ParameterModifier modifier)
    {
        return new LocalVariable(name, type) { Parameter = new Parameter(name, type, modifier) };
    }

    private static LocalReferenceExpression Read(LocalVariable local)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), local);
    }
}