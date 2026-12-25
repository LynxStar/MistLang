using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.ClosingFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class ClosedContainmentDecisionTests
{
    [Theory]
    [InlineData(SubstructuralDiscipline.None, false)]
    [InlineData(SubstructuralDiscipline.Relevant, true)]
    [InlineData(SubstructuralDiscipline.Linear, true)]
    [InlineData(SubstructuralDiscipline.Affine, true)]
    public void AnOrdinaryProjectionCannotAcquireADisciplineThroughAnOpenParameter(SubstructuralDiscipline discipline, bool refused)
    {
        var list = new ClassType("List<>", "Probe", null, null, null)
        {
            IsUndisciplinedProjection = true,
            ProjectionMode = OwnershipKind.Unrestricted,
        };
        var slot = DeclarationFragments.Parameter(list, list.Scope, "T");
        slot.ProjectedOwnership = OwnershipKind.Unrestricted;
        var model = new HandBuiltModel();
        var optional = new UnionType([slot, model.Type("Void")]);
        AddStorage(list, "items", new ConstructedType(model.Type("Array<,>"), [optional, new LiftedType(model.Type("Int32"), 2L)]), false);
        var item = HandBuiltModel.Class("Item");
        item.Modifiers = new MemberModifiers { Discipline = discipline };

        Assert.Equal(refused, JudgeStorage(new ConstructedType(list, [item])).Any());
    }

    [Theory]
    [InlineData(Accessibility.Internal, true, true)]
    [InlineData(Accessibility.Public, true, false)]
    [InlineData(Accessibility.Internal, false, false)]
    public void ANestedTypeMayReadTheStorageArrayOnlyWhenNoOtherAssemblyCanBuildIt(Accessibility constructed, bool nested, bool expected)
    {
        var model = new HandBuiltModel();
        var list = HandBuiltModel.Class("List<>");
        var copied = new TypeParameter("T", 0, list.Scope, list);
        list.CopiedSlot = copied;
        var walk = new StructType("Enumerator", "Probe", new Scope(null), nested ? list : null, null);
        var array = model.Type("Array<,>");
        var stored = new ConstructedType(array, [copied, new LiftedType(model.Type("Int32"), 2L)]);

        Assert.False(ClosedContainment.ViewsStorage(walk, stored));

        walk.ConstructorsList.Add(new Constructor("Enumerator", walk, [], new MemberModifiers { Accessibility = constructed }));

        Assert.Equal(expected, ClosedContainment.ViewsStorage(walk, stored));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AClosingDoesNotRepeatTheLinearCounterexampleForOptionalStorage(bool property)
    {
        var box = HandBuiltModel.Class("Box<>");
        box.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Affine };
        var parameter = DeclarationFragments.Parameter(box, box.Scope, "T");
        parameter.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Affine));
        var field = new UnionType([parameter, HandBuiltModel.Struct("Void")]);
        AddStorage(box, "Item", field, property);
        var page = HandBuiltModel.Class("Page");
        page.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Linear };

        Assert.Equal(SubstructuralDiscipline.Linear, DisciplineAnalyzer.FieldRefusal(box.Discipline, field)?.Held);
        Assert.Empty(JudgeStorage(new ConstructedType(box, [page])));
    }

    [Theory]
    [InlineData(true, false, SubstructuralDiscipline.Relevant, true)]
    [InlineData(true, false, SubstructuralDiscipline.None, false)]
    [InlineData(false, false, SubstructuralDiscipline.Relevant, false)]
    [InlineData(true, true, SubstructuralDiscipline.Relevant, false)]
    public void AClosedPropertyMustMeetTheDisciplineOfItsInstanceStorage(
        bool automatic, bool isStatic, SubstructuralDiscipline held, bool refused)
    {
        var box = HandBuiltModel.Class("Box<>");
        var parameter = DeclarationFragments.Parameter(box, box.Scope, "T");
        AddProperty(box, "Stored", parameter, automatic, isStatic);
        var argument = HandBuiltModel.Class("Resource");
        argument.Modifiers = new MemberModifiers { Discipline = held };
        var closed = new ConstructedType(box, [argument]);

        var violations = JudgeStorage(closed);

        if(!refused)
        {
            Assert.Empty(violations);
            return;
        }

        var violation = Assert.Single(violations);
        Assert.Same(closed, violation.Container);
        Assert.Equal("Stored", violation.Slot);
        Assert.Equal(SubstructuralDiscipline.Relevant, violation.Held);
    }

    [Theory]
    [InlineData(true, SubstructuralDiscipline.Relevant, SubstructuralDiscipline.None, true)]
    [InlineData(false, SubstructuralDiscipline.Relevant, SubstructuralDiscipline.None, true)]
    [InlineData(true, SubstructuralDiscipline.None, SubstructuralDiscipline.None, false)]
    [InlineData(false, SubstructuralDiscipline.None, SubstructuralDiscipline.None, false)]
    [InlineData(true, SubstructuralDiscipline.Relevant, SubstructuralDiscipline.Relevant, false)]
    public void AClosedUnionSlotMustMeetTheDisciplineOfItsInstanceStorage(
        bool property, SubstructuralDiscipline held, SubstructuralDiscipline container, bool refused)
    {
        var box = HandBuiltModel.Class("Box<>");
        box.Modifiers = new MemberModifiers { Discipline = container };
        var parameter = DeclarationFragments.Parameter(box, box.Scope, "T");
        var union = new UnionType([parameter, HandBuiltModel.Struct("Void")]);
        AddStorage(box, "Stored", union, property);

        var argument = HandBuiltModel.Class("Resource");
        argument.Modifiers = new MemberModifiers { Discipline = held };
        var closed = new ConstructedType(box, [argument]);

        var violations = JudgeStorage(closed);
        if(!refused)
        {
            Assert.Empty(violations);
            return;
        }

        var violation = Assert.Single(violations);
        Assert.Same(closed, violation.Container);
        Assert.Equal("Stored", violation.Slot);
        Assert.Equal(held, violation.Held);
    }

    [Theory]
    [InlineData(false, SubstructuralDiscipline.None, SubstructuralDiscipline.Relevant, true)]
    [InlineData(true, SubstructuralDiscipline.None, SubstructuralDiscipline.Relevant, true)]
    [InlineData(false, SubstructuralDiscipline.None, SubstructuralDiscipline.None, false)]
    [InlineData(true, SubstructuralDiscipline.None, SubstructuralDiscipline.None, false)]
    [InlineData(false, SubstructuralDiscipline.Relevant, SubstructuralDiscipline.Relevant, false)]
    public void AConstructedSlotUsesTheDisciplineOfItsSubstitutedType(
        bool projection, SubstructuralDiscipline container, SubstructuralDiscipline held, bool refused)
    {
        var box = HandBuiltModel.Class("Box<>");
        box.Modifiers = new MemberModifiers { Discipline = container };
        var parameter = DeclarationFragments.Parameter(box, box.Scope, "T");
        var ordinary = HandBuiltModel.Struct("Int32");
        var result = new HandBuiltModel().Type(projection ? "ResultSuccess<>" : "Result<,>");
        AddStorage(box, "Stored", new ConstructedType(result, projection ? [parameter] : [parameter, ordinary]), property: false);
        var argument = HandBuiltModel.Class("Resource");
        argument.Modifiers = new MemberModifiers { Discipline = held };
        var closed = new ConstructedType(box, [argument]);

        var violations = JudgeStorage(closed);
        if(!refused)
        {
            Assert.Empty(violations);
            return;
        }

        var violation = Assert.Single(violations);
        Assert.Same(closed, violation.Container);
        Assert.Equal("Stored", violation.Slot);
        Assert.Equal(held, violation.Held);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ASlotAlreadyRefusedAtDeclarationIsNotReportedAtClosing(bool constructed)
    {
        var box = HandBuiltModel.Class("Box<>");
        var parameter = DeclarationFragments.Parameter(box, box.Scope, "T");
        var resource = HandBuiltModel.Class("Resource");
        resource.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant };
        AddProperty(box, "Stored", constructed
            ? new ConstructedType(new HandBuiltModel().Type("Result<,>"), [parameter, resource])
            : new UnionType([parameter, resource]), automatic: true, isStatic: false);
        var closed = new ConstructedType(box, [HandBuiltModel.Struct("Int32")]);

        Assert.Empty(JudgeStorage(closed));
    }

    [Theory]
    [InlineData(false, SubstructuralDiscipline.None, SubstructuralDiscipline.Relevant)]
    [InlineData(true, SubstructuralDiscipline.None, SubstructuralDiscipline.Relevant)]
    [InlineData(false, SubstructuralDiscipline.None, SubstructuralDiscipline.None)]
    [InlineData(true, SubstructuralDiscipline.None, SubstructuralDiscipline.None)]
    [InlineData(true, SubstructuralDiscipline.Relevant, SubstructuralDiscipline.Relevant)]
    public void AClosedTupleSlotCannotStoreAMemberThatNeedsDropping(
        bool property, SubstructuralDiscipline container, SubstructuralDiscipline held)
    {
        var box = HandBuiltModel.Class("Box<>");
        box.Modifiers = new MemberModifiers { Discipline = container };
        var parameter = DeclarationFragments.Parameter(box, box.Scope, "T");
        AddStorage(box, "Stored", new TupleType([parameter, HandBuiltModel.Struct("Int32")]), property);
        var argument = HandBuiltModel.Class("Resource");
        argument.Modifiers = new MemberModifiers { Discipline = held };
        var closed = new ConstructedType(box, [argument]);

        var violations = JudgeStorage(closed);

        if(container != SubstructuralDiscipline.None || held == SubstructuralDiscipline.None)
        {
            Assert.Empty(violations);
            return;
        }

        var violation = Assert.Single(violations);
        Assert.Same(closed, violation.Container);
        Assert.Equal("Stored", violation.Slot);
        Assert.Equal(held, violation.Held);
    }

    [Theory]
    [InlineData(SubstructuralDiscipline.None)]
    [InlineData(SubstructuralDiscipline.Relevant)]
    public void ADirectNestedClosingChecksStorageTypedByTheEnclosingParameter(SubstructuralDiscipline discipline)
    {
        var outer = HandBuiltModel.Class("Outer<>");
        var plain = new ClassType("Plain", "Probe", new Scope(outer.Scope), outer, null);
        AddStorage(plain, "Stored", DeclarationFragments.Parameter(outer, outer.Scope, "T"), property: false);
        var argument = HandBuiltModel.Class("Resource");
        argument.Modifiers = new MemberModifiers { Discipline = discipline };
        var enclosing = new ConstructedType(outer, [argument]);
        var closing = new ConstructedType(plain, [], enclosing);

        var findings = JudgeStorage(closing);

        if(discipline == SubstructuralDiscipline.None)
        {
            Assert.Empty(findings);
            return;
        }

        var violation = Assert.Single(findings);
        Assert.Same(plain, violation.Container.Definition);
        Assert.Same(enclosing, violation.Container.Enclosing);
        Assert.Equal("Stored", violation.Slot);
        Assert.Equal(discipline, violation.Held);
    }
}