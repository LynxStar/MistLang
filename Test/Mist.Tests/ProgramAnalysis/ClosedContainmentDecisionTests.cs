using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class ClosedContainmentDecisionTests
{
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

        var violations = ClosedContainment.Violations(closed, TypeSubstitution.ForReceiver(closed), interner: null);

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
    [InlineData(false)]
    [InlineData(true)]
    public void ABackedPropertyCanLeadToIncompatibleStorageInAnotherGenericType(bool union)
    {
        var holder = HandBuiltModel.Class("Holder<>");
        var innerParameter = DeclarationFragments.Parameter(holder, holder.Scope, "T");
        AddProperty(holder, "Resource", innerParameter, automatic: true, isStatic: false);
        var box = HandBuiltModel.Class("Box<>");
        var outerParameter = DeclarationFragments.Parameter(box, box.Scope, "T");
        IMistType forwarded = union ? new UnionType([outerParameter, HandBuiltModel.Struct("Void")]) : outerParameter;
        AddProperty(box, "Stored", new ConstructedType(holder, [forwarded]), automatic: true, isStatic: false);
        var argument = HandBuiltModel.Class("Resource");
        argument.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant };
        var closed = new ConstructedType(box, [argument]);

        var violation = Assert.Single(ClosedContainment.Violations(closed, TypeSubstitution.ForReceiver(closed), interner: null));

        Assert.Equal("Resource", violation.Slot);
        var closedArgument = Assert.Single(violation.Container.TypeArguments);
        if(union)
        {
            Assert.Contains(argument, Assert.IsType<UnionType>(closedArgument).Constituents);
        }
        else
        {
            Assert.Same(argument, closedArgument);
        }

        Assert.Equal(SubstructuralDiscipline.Relevant, violation.Held);
        Assert.Contains("through field 'Stored'", violation.Reason);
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
        if(property)
        {
            AddProperty(box, "Stored", union, automatic: true, isStatic: false);
        }
        else
        {
            box.FieldsList.Add(new Field("Stored", union, OwnershipKind.Unrestricted, default) { DeclaringType = box });
        }

        var argument = HandBuiltModel.Class("Resource");
        argument.Modifiers = new MemberModifiers { Discipline = held };
        var closed = new ConstructedType(box, [argument]);

        var violations = ClosedContainment.Violations(closed, TypeSubstitution.ForReceiver(closed), interner: null);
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

    [Fact]
    public void AUnionSlotAlreadyRefusedAtDeclarationIsNotReportedAtClosing()
    {
        var box = HandBuiltModel.Class("Box<>");
        var parameter = DeclarationFragments.Parameter(box, box.Scope, "T");
        var resource = HandBuiltModel.Class("Resource");
        resource.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant };
        AddProperty(box, "Stored", new UnionType([parameter, resource]), automatic: true, isStatic: false);
        var closed = new ConstructedType(box, [HandBuiltModel.Struct("Int32")]);

        Assert.Empty(ClosedContainment.Violations(closed, TypeSubstitution.ForReceiver(closed), interner: null));
    }

    private static void AddProperty(ConcreteType owner, string name, IMistType type, bool automatic, bool isStatic)
    {
        owner.PropertiesList.Add(new Property(name, type, new MemberModifiers { IsStatic = isStatic })
        {
            DeclaringType = owner,
            Getter = new PropertyAccessor { IsAuto = automatic },
        });
    }
}