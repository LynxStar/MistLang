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
        AddStorage(box, "Stored", union, property);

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

        var violations = ClosedContainment.Violations(closed, TypeSubstitution.ForReceiver(closed), interner: null);

        if(held == SubstructuralDiscipline.None)
        {
            Assert.Empty(violations);
            return;
        }

        var violation = Assert.Single(violations);
        Assert.Same(closed, violation.Container);
        Assert.Equal("Stored", violation.Slot);
        Assert.Equal(held, violation.Held);
        if(container == held)
        {
            Assert.Contains("nothing drops a tuple by its members", violation.Reason);
        }
    }

    [Theory]
    [InlineData(false, false, SubstructuralDiscipline.Relevant)]
    [InlineData(false, true, SubstructuralDiscipline.Relevant)]
    [InlineData(false, false, SubstructuralDiscipline.None)]
    [InlineData(false, true, SubstructuralDiscipline.None)]
    [InlineData(true, false, SubstructuralDiscipline.Relevant)]
    public void AGenericHolderInACompositeSlotMustAlsoMeetItsOwnDiscipline(
        bool tuple, bool property, SubstructuralDiscipline held)
    {
        var cell = HandBuiltModel.Class("Cell<>");
        var innerParameter = DeclarationFragments.Parameter(cell, cell.Scope, "T");
        AddStorage(cell, "Value", innerParameter, property);
        var box = HandBuiltModel.Class("Box<>");
        var outerParameter = DeclarationFragments.Parameter(box, box.Scope, "T");
        var openCell = new ConstructedType(cell, [outerParameter]);
        IMistType composite = tuple ? new TupleType([openCell, HandBuiltModel.Struct("Int32")]) : new UnionType([openCell, HandBuiltModel.Struct("Void")]);
        AddStorage(box, "Stored", composite, property: false);
        var argument = HandBuiltModel.Class("Resource");
        argument.Modifiers = new MemberModifiers { Discipline = held };
        var closed = new ConstructedType(box, [argument]);

        var violations = ClosedContainment.Violations(closed, TypeSubstitution.ForReceiver(closed), interner: null);

        if(held == SubstructuralDiscipline.None)
        {
            Assert.Empty(violations);
            return;
        }

        var violation = Assert.Single(violations);
        Assert.Same(cell, violation.Container.Definition);
        Assert.Same(argument, Assert.Single(violation.Container.TypeArguments));
        Assert.Equal("Value", violation.Slot);
        Assert.Equal(held, violation.Held);
        Assert.Contains("through field 'Stored'", violation.Reason);
    }

    [Fact]
    public void EarlierUnionMembersDoNotPreventCheckingLaterMembers()
    {
        var box = HandBuiltModel.Class("Box<>");
        var parameter = DeclarationFragments.Parameter(box, box.Scope, "T");
        var cell = HandBuiltModel.Class("Cell<>");
        var innerParameter = DeclarationFragments.Parameter(cell, cell.Scope, "T");
        AddStorage(cell, "Value", innerParameter, property: false);
        var parts = Enumerable.Range(0, 8).Select(index =>
        {
            var sibling = HandBuiltModel.Class($"EarlierSibling{index}<>");
            _ = DeclarationFragments.Parameter(sibling, sibling.Scope, "T");
            return new ConstructedType(sibling, [parameter]);
        });
        AddStorage(box, "Stored", new UnionType([.. parts, new ConstructedType(cell, [parameter])]), property: false);
        var resource = HandBuiltModel.Class("Resource");
        resource.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant };
        var closed = new ConstructedType(box, [resource]);

        var violation = Assert.Single(ClosedContainment.Violations(closed, TypeSubstitution.ForReceiver(closed), interner: null));

        Assert.Same(cell, violation.Container.Definition);
        Assert.Equal("Value", violation.Slot);
    }

    [Theory]
    [InlineData(false, SubstructuralDiscipline.Relevant)]
    [InlineData(true, SubstructuralDiscipline.Relevant)]
    [InlineData(false, SubstructuralDiscipline.None)]
    [InlineData(true, SubstructuralDiscipline.None)]
    public void AClosedGenericBaseMustMeetTheDisciplineOfItsOwnStorage(bool property, SubstructuralDiscipline discipline)
    {
        var cell = HandBuiltModel.Class("Cell<>");
        var cellParameter = DeclarationFragments.Parameter(cell, cell.Scope, "Content");
        AddStorage(cell, "Value", cellParameter, property);
        var box = HandBuiltModel.Class("Box<>");
        var boxParameter = DeclarationFragments.Parameter(box, box.Scope, "Item");
        box.BaseType = new ConstructedType(cell, [boxParameter]);
        var resource = HandBuiltModel.Class("Resource");
        resource.Modifiers = new MemberModifiers { Discipline = discipline };
        var closed = new ConstructedType(box, [resource]);

        var violations = ClosedContainment.Violations(closed, TypeSubstitution.ForReceiver(closed), interner: null);
        if(discipline == SubstructuralDiscipline.None)
        {
            Assert.Empty(violations);
            return;
        }

        var violation = Assert.Single(violations);
        Assert.Same(cell, violation.Container.Definition);
        Assert.Same(resource, Assert.Single(violation.Container.TypeArguments));
        Assert.Equal("Value", violation.Slot);
        Assert.Contains("through the base of 'Box<Resource>'", violation.Reason);
    }

    [Fact]
    public void AFiniteChainOfDistinctGenericHoldersReachesTheNinthLink()
    {
        var terminal = HandBuiltModel.Class("Holder9<>");
        var terminalParameter = DeclarationFragments.Parameter(terminal, terminal.Scope, "T");
        AddStorage(terminal, "Value", terminalParameter, property: false);
        var next = terminal;

        for(var index = 8; index >= 0; index--)
        {
            var holder = HandBuiltModel.Class($"Holder{index}<>");
            var parameter = DeclarationFragments.Parameter(holder, holder.Scope, "T");
            AddStorage(holder, "Link", new ConstructedType(next, [parameter]), property: false);
            next = holder;
        }

        var resource = HandBuiltModel.Class("Resource");
        resource.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant };
        var closed = new ConstructedType(next, [resource]);

        var violation = Assert.Single(ClosedContainment.Violations(closed, TypeSubstitution.ForReceiver(closed), interner: null));

        Assert.Same(terminal, violation.Container.Definition);
        Assert.Same(resource, Assert.Single(violation.Container.TypeArguments));
        Assert.Equal("Value", violation.Slot);
    }

    [Fact]
    public void AFiniteTypeArgumentCanNestTheSameGenericHolder()
    {
        var box = HandBuiltModel.Class("Box<>");
        var parameter = DeclarationFragments.Parameter(box, box.Scope, "T");
        AddStorage(box, "Value", parameter, property: false);
        var resource = HandBuiltModel.Class("Resource");
        resource.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant };
        var terminal = new ConstructedType(box, [resource]);
        var closed = terminal;
        for(var index = 0; index < 12; index++)
        {
            closed = new ConstructedType(box, [closed]);
        }

        var violation = Assert.Single(ClosedContainment.Violations(closed, TypeSubstitution.ForReceiver(closed), interner: null));

        Assert.Same(terminal, violation.Container);
        Assert.Equal("Value", violation.Slot);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RecursiveStorageTerminatesForRepeatedAndGrowingClosings(bool grows)
    {
        var node = HandBuiltModel.Class("Node<>");
        var parameter = DeclarationFragments.Parameter(node, node.Scope, "T");
        var wrapper = HandBuiltModel.Class("Wrapper<>");
        _ = DeclarationFragments.Parameter(wrapper, wrapper.Scope, "T");
        IMistType argument = grows ? new ConstructedType(wrapper, [parameter]) : parameter;
        AddStorage(node, "Next", new ConstructedType(node, [argument]), property: false);
        var closed = new ConstructedType(node, [HandBuiltModel.Struct("Int32")]);

        Assert.Empty(ClosedContainment.Violations(closed, TypeSubstitution.ForReceiver(closed), interner: null));
    }

    private static void AddStorage(ConcreteType owner, string name, IMistType type, bool property)
    {
        if(property)
        {
            AddProperty(owner, name, type, automatic: true, isStatic: false);
        }
        else
        {
            owner.FieldsList.Add(new Field(name, type, OwnershipKind.Unrestricted, default) { DeclaringType = owner });
        }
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