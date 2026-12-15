using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class ConstraintOwnershipDecisionTests
{
    private static readonly CloneDerivation Clones = new([]);

    private readonly DeclarationFragments fragment = new();

    [Theory]
    [InlineData(TypeParameterConstraintKind.Owned, SubstructuralDiscipline.None, true, true)]
    [InlineData(TypeParameterConstraintKind.Owned, SubstructuralDiscipline.None, false, false)]
    [InlineData(TypeParameterConstraintKind.Owned, SubstructuralDiscipline.Linear, false, false)]
    [InlineData(TypeParameterConstraintKind.Owned, SubstructuralDiscipline.Affine, false, false)]
    [InlineData(TypeParameterConstraintKind.Owned, SubstructuralDiscipline.Relevant, false, false)]
    [InlineData(TypeParameterConstraintKind.Linear, SubstructuralDiscipline.Linear, false, true)]
    [InlineData(TypeParameterConstraintKind.Linear, SubstructuralDiscipline.Affine, false, false)]
    [InlineData(TypeParameterConstraintKind.Affine, SubstructuralDiscipline.Linear, false, true)]
    [InlineData(TypeParameterConstraintKind.Affine, SubstructuralDiscipline.Affine, false, true)]
    [InlineData(TypeParameterConstraintKind.Affine, SubstructuralDiscipline.Relevant, false, false)]
    [InlineData(TypeParameterConstraintKind.Relevant, SubstructuralDiscipline.Linear, false, true)]
    [InlineData(TypeParameterConstraintKind.Relevant, SubstructuralDiscipline.Relevant, false, true)]
    [InlineData(TypeParameterConstraintKind.Relevant, SubstructuralDiscipline.Affine, false, false)]
    public void AConcreteArgumentMustHaveTheRequiredStanding(
        TypeParameterConstraintKind kind, SubstructuralDiscipline discipline, bool owned, bool admitted)
    {
        var argument = Type("Argument", discipline, owned);

        Assert.Equal(admitted, ConstraintAnalyzer.Satisfies(argument, new KeywordConstraint(kind), fragment.Built.Interner, Clones));
    }

    [Theory]
    [InlineData(TypeParameterConstraintKind.Owned, SubstructuralDiscipline.None, true, true)]
    [InlineData(TypeParameterConstraintKind.Owned, SubstructuralDiscipline.Linear, false, false)]
    [InlineData(TypeParameterConstraintKind.Linear, SubstructuralDiscipline.Linear, false, true)]
    [InlineData(TypeParameterConstraintKind.Relevant, SubstructuralDiscipline.Relevant, false, true)]
    public void AnOptionalInheritsItsMembersStanding(
        TypeParameterConstraintKind kind, SubstructuralDiscipline discipline, bool owned, bool admitted)
    {
        var argument = new UnionType([Type("Payload", discipline, owned), HandBuiltModel.Struct("Void")]);

        Assert.Equal(admitted, ConstraintAnalyzer.Satisfies(argument, new KeywordConstraint(kind), fragment.Built.Interner, Clones));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ALendableCompositeDoesNotSatisfyOwned(bool withClass)
    {
        IMistType other = withClass ? Type("Box", SubstructuralDiscipline.None) : new StructType("Void", "Standard", new Scope(null), null, null);
        var argument = new UnionType([HandBuiltModel.OwnedStruct("Gauge"), other]);

        Assert.False(ConstraintAnalyzer.Satisfies(argument, new KeywordConstraint(TypeParameterConstraintKind.Owned), fragment.Built.Interner, Clones));
    }

    [Fact]
    public void AnUnmodifiedSubclassOfAnOwnedClassSatisfiesOwned()
    {
        var argument = Type("Derived", SubstructuralDiscipline.None);
        argument.BaseType = Type("Base", SubstructuralDiscipline.None, owned: true);

        Assert.True(ConstraintAnalyzer.Satisfies(argument, new KeywordConstraint(TypeParameterConstraintKind.Owned), fragment.Built.Interner, Clones));
    }

    [Theory]
    [InlineData(TypeParameterConstraintKind.Linear, SubstructuralDiscipline.Linear)]
    [InlineData(TypeParameterConstraintKind.Affine, SubstructuralDiscipline.Affine)]
    [InlineData(TypeParameterConstraintKind.Relevant, SubstructuralDiscipline.Relevant)]
    public void ADisciplinedTupleCannotMeetAConstraintThatRequiresDroppingIt(
        TypeParameterConstraintKind kind, SubstructuralDiscipline discipline)
    {
        var argument = new TupleType([Type("Payload", discipline), Type("Other", SubstructuralDiscipline.None, owned: true)]);

        Assert.False(ConstraintAnalyzer.Satisfies(argument, new KeywordConstraint(kind), fragment.Built.Interner, Clones));
    }

    [Fact]
    public void AnOrdinaryUnionDoesNotSatisfyRelevant()
    {
        var argument = new UnionType([Type("Left", SubstructuralDiscipline.None), Type("Right", SubstructuralDiscipline.None)]);

        Assert.False(ConstraintAnalyzer.Satisfies(argument, new KeywordConstraint(TypeParameterConstraintKind.Relevant), fragment.Built.Interner, Clones));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AConstructorConstraintStillChecksItsSignatureWithoutAnInterner(bool declaresConstructor)
    {
        var argument = Type("Product", SubstructuralDiscipline.None);
        var input = HandBuiltModel.Struct("Int32");
        var required = new ConstructorConstraint([input]);

        if(declaresConstructor)
        {
            argument.ConstructorsList.Add(new Constructor("Product", argument, [new Parameter("value", input)], DeclarationFragments.Public)
            {
                DeclaringType = argument,
            });
        }

        Assert.Equal(declaresConstructor, ConstraintAnalyzer.Satisfies(argument, required, interner: null, Clones));
    }

    [Fact]
    public void AnUnresolvedArgumentDoesNotCascade()
    {
        var parameter = new TypeParameter("T", 0, new Scope(null), null);
        var argument = ErrorType.Instance;
        var closing = new TypeArgumentClosing(parameter, argument, HandBuiltModel.Node(), TypeSubstitution.Empty.With(parameter, argument));

        Assert.Null(ConstraintAnalyzer.Decide(closing, new KeywordConstraint(TypeParameterConstraintKind.Owned), fragment.Built.Interner, Clones));
    }

    private ClassType Type(string name, SubstructuralDiscipline discipline, bool owned = false)
    {
        var type = fragment.Class(name);
        type.Modifiers = DeclarationFragments.Public with { Discipline = discipline, IsOwned = owned };
        return type;
    }
}