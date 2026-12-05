using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class DropCandidatesTests
{
    private static readonly MemberModifiers Linear = new() { Discipline = SubstructuralDiscipline.Linear };
    private static readonly MemberModifiers Relevant = new() { Discipline = SubstructuralDiscipline.Relevant };

    private readonly ClassType holder = OwnedSlotFragments.Class("Box<>", default);
    private readonly StructType int32 = new("Int32", "Standard", new Scope(null), null, null);

    [Fact]
    public void AClassKeywordAdmitsALinearClassAndNotALinearStruct()
    {
        var admitted = OwnedSlotFragments.Class("Admitted", Linear);
        var refused = UsesFragments.Struct("Refused", Linear);

        Assert.Equal([admitted], For(Parameter(TypeParameterConstraintKind.Linear, TypeParameterConstraintKind.Class), admitted, refused));
    }

    [Fact]
    public void AStructKeywordAdmitsALinearStructAndNotALinearClass()
    {
        var admitted = UsesFragments.Struct("Admitted", Linear);
        var refused = OwnedSlotFragments.Class("Refused", Linear);

        Assert.Equal([admitted], For(Parameter(TypeParameterConstraintKind.Linear, TypeParameterConstraintKind.Struct), admitted, refused));
    }

    [Fact]
    public void AReadonlyKeywordAdmitsAReadonlyCandidateAndNotAMutableOne()
    {
        var admitted = OwnedSlotFragments.Class("Admitted", Linear with { IsReadonly = true });
        var refused = OwnedSlotFragments.Class("Refused", Linear);

        Assert.Equal([admitted], For(Parameter(TypeParameterConstraintKind.Linear, TypeParameterConstraintKind.Readonly), admitted, refused));
    }

    [Fact]
    public void AMutableKeywordAdmitsAMutableCandidateAndNotAReadonlyOne()
    {
        var admitted = OwnedSlotFragments.Class("Admitted", Linear);
        var refused = OwnedSlotFragments.Class("Refused", Linear with { IsReadonly = true });

        Assert.Equal([admitted], For(Parameter(TypeParameterConstraintKind.Linear, TypeParameterConstraintKind.Mutable), admitted, refused));
    }

    [Fact]
    public void ASecondDropKeywordAdmitsOnlyACandidateThatMeetsBoth()
    {
        var admitted = OwnedSlotFragments.Class("Admitted", Relevant with { IsOwned = true });
        var refused = OwnedSlotFragments.Class("Refused", new MemberModifiers { IsOwned = true });

        Assert.Equal([admitted], For(Parameter(TypeParameterConstraintKind.Owned, TypeParameterConstraintKind.Relevant), admitted, refused));
    }

    [Fact]
    public void ARelevantParameterAdmitsALinearCandidate()
    {
        var token = OwnedSlotFragments.Class("Token", Linear);

        Assert.Equal([token], For(Parameter(TypeParameterConstraintKind.Relevant), token));
    }

    [Fact]
    public void AGenericSubclassOverItsOwnParameterMeetsAClosedBound()
    {
        var basis = OwnedSlotFragments.Class("Base<>", default);
        _ = DeclarationFragments.Parameter(basis, basis.Scope, "T");
        var admitted = OwnedSlotFragments.Class("Sub<>", Linear);
        admitted.BaseType = new ConstructedType(basis, [DeclarationFragments.Parameter(admitted, admitted.Scope, "U")]);
        var refused = OwnedSlotFragments.Class("Other", Linear);
        refused.BaseType = new ConstructedType(basis, [holder]);
        var parameter = Parameter(TypeParameterConstraintKind.Linear);
        parameter.ConstraintsList.Add(new TypeConstraint(new ConstructedType(basis, [int32])));

        Assert.Equal([admitted], For(parameter, basis, admitted, refused));
    }

    private static ConcreteType[] For(TypeParameter parameter, params ConcreteType[] program)
    {
        return [.. new DropCandidates(program, new CloneDerivation(program)).For(parameter)];
    }

    private TypeParameter Parameter(params TypeParameterConstraintKind[] keywords)
    {
        var parameter = DeclarationFragments.Parameter(holder, holder.Scope, $"T{holder.TypeParametersList.Count}");

        foreach(var keyword in keywords)
        {
            parameter.ConstraintsList.Add(new KeywordConstraint(keyword));
        }

        return parameter;
    }
}