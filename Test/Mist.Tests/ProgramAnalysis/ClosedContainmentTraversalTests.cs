using Mist.Generated;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.ClosingFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class ClosedContainmentTraversalTests
{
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

        var violation = Assert.Single(ReachStorageViolations(closed));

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

        var violations = ReachStorageViolations(closed);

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

        var violation = Assert.Single(ReachStorageViolations(closed));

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

        var violations = ReachStorageViolations(closed);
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

        var violation = Assert.Single(ReachStorageViolations(closed));

        Assert.Same(terminal, violation.Container.Definition);
        Assert.Same(resource, Assert.Single(violation.Container.TypeArguments));
        Assert.Equal("Value", violation.Slot);
    }

    [Theory]
    [InlineData(false, SubstructuralDiscipline.Relevant)]
    [InlineData(false, SubstructuralDiscipline.None)]
    [InlineData(true, SubstructuralDiscipline.Relevant)]
    public void ARepeatedHolderChecksTheLastLinkOfAFiniteGrowingPath(bool carryPreviousLink, SubstructuralDiscipline discipline)
    {
        var holder = HandBuiltModel.Class("Holder<>");
        AddStorage(holder, "Stored", DeclarationFragments.Parameter(holder, holder.Scope, "T"), property: false);
        var padding = HandBuiltModel.Class("Padding<>");
        _ = DeclarationFragments.Parameter(padding, padding.Scope, "T");
        var terminal = HandBuiltModel.Class("Link9<,>");
        AddStorage(terminal, "Value", DeclarationFragments.Parameter(terminal, terminal.Scope, "T"), property: false);
        _ = DeclarationFragments.Parameter(terminal, terminal.Scope, "P");
        var next = terminal;

        for(var index = 8; index >= 0; index--)
        {
            var link = HandBuiltModel.Class($"Link{index}<,>");
            var value = DeclarationFragments.Parameter(link, link.Scope, "T");
            var currentPadding = DeclarationFragments.Parameter(link, link.Scope, "P");
            var wrapped = carryPreviousLink ? new ConstructedType(link, [value, currentPadding]) : new ConstructedType(padding, [currentPadding]);
            var nextLink = new ConstructedType(next, [value, wrapped]);
            AddStorage(link, "Next", new ConstructedType(holder, [nextLink]), property: false);
            next = link;
        }

        var argument = discipline == SubstructuralDiscipline.None ? HandBuiltModel.Struct("Int32") : (ConcreteType)HandBuiltModel.Class("Resource");
        argument.Modifiers = new MemberModifiers { Discipline = discipline };
        var firstLink = new ConstructedType(next, [argument, HandBuiltModel.Struct("Int32")]);
        var closed = new ConstructedType(holder, [firstLink]);
        var violations = ReachStorageViolations(closed);

        if(discipline == SubstructuralDiscipline.None)
        {
            Assert.Empty(violations);
            return;
        }

        var violation = Assert.Single(violations);
        Assert.Same(terminal, violation.Container.Definition);
        Assert.Same(argument, violation.Container.TypeArguments[0]);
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

        var violation = Assert.Single(ReachStorageViolations(closed));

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

        Assert.Empty(ReachStorageViolations(closed));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RecursiveStorageChecksANewlyForwardedGenericHolder(bool initiallyHiddenInPadding)
    {
        var holder = HandBuiltModel.Class("Holder<>");
        AddStorage(holder, "Stored", DeclarationFragments.Parameter(holder, holder.Scope, "T"), property: false);
        var resource = HandBuiltModel.Class("Resource");
        resource.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant };
        var hidden = new ConstructedType(holder, [resource]);
        var padding = HandBuiltModel.Class("Padding<>");
        _ = DeclarationFragments.Parameter(padding, padding.Scope, "T");
        var parked = new ConstructedType(padding, [hidden]);
        var safe = new ConstructedType(holder, [new ConstructedType(padding, [resource])]);
        var admittedUnion = new UnionType([parked, safe]);
        var violations = initiallyHiddenInPadding
            ? ForwardThroughUnionRecursion(admittedUnion, admittedUnion, hidden)
            : ForwardThroughUnionRecursion(HandBuiltModel.Struct("Int32"), HandBuiltModel.Class("String"), hidden);

        var violation = Assert.Single(violations);

        Assert.Same(hidden, violation.Container);
        Assert.Equal("Stored", violation.Slot);
    }

    [Fact]
    public void RecursiveStorageChecksARelevantArgumentWhenItMovesToAStoredPosition()
    {
        var intType = HandBuiltModel.Struct("Int32");
        var resource = HandBuiltModel.Class("Resource<>");
        resource.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant };
        _ = DeclarationFragments.Parameter(resource, resource.Scope, "T");
        var relevant = new ConstructedType(resource, [intType]);
        var holder = HandBuiltModel.Class("Holder<,>");
        AddStorage(holder, "Stored", DeclarationFragments.Parameter(holder, holder.Scope, "T"), property: false);
        _ = DeclarationFragments.Parameter(holder, holder.Scope, "Padding");
        var admitted = new ConstructedType(holder, [intType, relevant]);
        var refused = new ConstructedType(holder, [relevant, relevant]);
        var admittedUnion = new UnionType([admitted, intType]);

        var violation = Assert.Single(ForwardThroughUnionRecursion(admittedUnion, admittedUnion, refused));

        Assert.Same(refused, violation.Container);
        Assert.Equal("Stored", violation.Slot);
    }

    [Theory]
    [InlineData(SubstructuralDiscipline.None, false)]
    [InlineData(SubstructuralDiscipline.Relevant, false)]
    [InlineData(SubstructuralDiscipline.None, true)]
    [InlineData(SubstructuralDiscipline.Relevant, true)]
    public void RecursiveStorageChecksAValueForwardedThroughTwoCarrierClosings(SubstructuralDiscipline discipline, bool inherited)
    {
        var ordinary = HandBuiltModel.Struct("Int32");
        var resource = HandBuiltModel.Class("Resource");
        resource.Modifiers = new MemberModifiers { Discipline = discipline };
        var argument = discipline == SubstructuralDiscipline.None ? (IMistType)ordinary : resource;

        var carrier = HandBuiltModel.Class("Carrier<,>");
        _ = DeclarationFragments.Parameter(carrier, carrier.Scope, "Left");
        var right = DeclarationFragments.Parameter(carrier, carrier.Scope, "Right");
        var storage = carrier;
        if(inherited)
        {
            storage = HandBuiltModel.Class("Storage<>");
            var value = DeclarationFragments.Parameter(storage, storage.Scope, "Value");
            AddStorage(storage, "Stored", value, property: true);
            carrier.BaseType = new ConstructedType(storage, [right]);
        }
        else
        {
            AddStorage(carrier, "Stored", right, property: false);
        }

        var grow = HandBuiltModel.Class("Grow<,,>");
        var first = DeclarationFragments.Parameter(grow, grow.Scope, "First");
        var second = DeclarationFragments.Parameter(grow, grow.Scope, "Second");
        var third = DeclarationFragments.Parameter(grow, grow.Scope, "Third");
        AddStorage(grow, "Stored", first, property: false);
        AddStorage(grow, "Next", new ConstructedType(grow,
            [new ConstructedType(carrier, [first, second]), new ConstructedType(carrier, [second, third]), new ConstructedType(carrier, [third, third])]), property: false);
        var parked = new ConstructedType(carrier, [argument, ordinary]);
        var terminal = new ConstructedType(carrier, [ordinary, argument]);
        var closed = new ConstructedType(grow, [parked, parked, terminal]);

        var violations = ReachStorageViolations(closed).ToList();
        if(discipline == SubstructuralDiscipline.None)
        {
            Assert.Empty(violations);
            return;
        }

        Assert.NotEmpty(violations);
        Assert.All(violations, violation =>
        {
            Assert.Same(storage, violation.Container.Definition);
            Assert.Same(argument, violation.Container.TypeArguments[^1]);
            Assert.Equal("Stored", violation.Slot);
            Assert.Equal(discipline, violation.Held);
        });
    }

    [Fact]
    public void AConstructedSlotIsRefusedOnceAtTheFirstWrittenClosing()
    {
        var holder = HandBuiltModel.Class("Holder<>");
        var parameter = DeclarationFragments.Parameter(holder, holder.Scope, "T");
        var ordinary = HandBuiltModel.Struct("Int32");
        var result = new HandBuiltModel().Type("Result<,>");
        AddStorage(holder, "Stored", new ConstructedType(result, [parameter, ordinary]), property: false);
        var resource = HandBuiltModel.Class("Resource");
        resource.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant };
        var firstSite = HandBuiltModel.Node(10);
        TypeClosing[] closings =
        [
            new(holder, [resource], null, HandBuiltModel.Node(20), BoundIn: null),
            new(holder, [resource], null, firstSite, BoundIn: null),
        ];

        var (node, violation) = Assert.Single(FindViolations(closings, new TypeInterner()));

        Assert.Same(firstSite, node);
        Assert.Same(holder, violation.Container.Definition);
        Assert.Equal("Stored", violation.Slot);
        Assert.Equal(SubstructuralDiscipline.Relevant, violation.Held);
    }

    [Theory]
    [InlineData("Other", "Probe")]
    [InlineData("Resource", "OtherNamespace")]
    public void DistinctEnclosingArgumentsGiveDistinctFindingsAtTheirWrittenClosings(string otherName, string otherNamespace)
    {
        var outer = HandBuiltModel.Class("Outer<>");
        var inner = new ClassType("Inner<>", "Probe", new Scope(outer.Scope), outer, null);
        _ = DeclarationFragments.Parameter(inner, inner.Scope, "U");
        AddStorage(inner, "Stored", DeclarationFragments.Parameter(outer, outer.Scope, "T"), property: false);
        var firstArgument = HandBuiltModel.Class("Resource");
        firstArgument.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant };
        var secondArgument = new ClassType(otherName, otherNamespace, new Scope(null), null, null) { Modifiers = firstArgument.Modifiers };
        var interner = new TypeInterner();
        var first = interner.GetOrCreateConstructedType(outer, [firstArgument]);
        var second = interner.GetOrCreateConstructedType(outer, [secondArgument]);
        var firstSite = HandBuiltModel.Node();
        var secondSite = HandBuiltModel.Node();
        var ownArgument = HandBuiltModel.Struct("Int32");
        TypeClosing[] closings =
        [
            new(inner, [ownArgument], first, firstSite, BoundIn: null),
            new(inner, [ownArgument], second, secondSite, BoundIn: null),
            new(inner, [ownArgument], first, HandBuiltModel.Node(), BoundIn: null),
        ];

        var findings = FindViolations(closings, interner);

        Assert.Collection(findings, finding =>
        {
            Assert.Same(firstSite, finding.Node);
            Assert.Same(first, finding.Violation.Container.Enclosing);
            Assert.Equal("Stored", finding.Violation.Slot);
        }, finding =>
        {
            Assert.Same(secondSite, finding.Node);
            Assert.Same(second, finding.Violation.Container.Enclosing);
            Assert.Equal("Stored", finding.Violation.Slot);
        });
    }

    [Theory]
    [InlineData(false, SubstructuralDiscipline.Relevant)]
    [InlineData(false, SubstructuralDiscipline.None)]
    [InlineData(true, SubstructuralDiscipline.Relevant)]
    [InlineData(true, SubstructuralDiscipline.None)]
    public void AMethodClosingChecksStorageInItsSignatureOrBodyScope(bool inBody, SubstructuralDiscipline discipline)
    {
        var container = Cell();
        var owner = HandBuiltModel.Class("Program");
        var (method, parameter) = GenericMethod(owner, "Use");
        TypeClosing[] uses = inBody ? [new TypeClosing(container, [parameter], null, HandBuiltModel.Node(), new BodyScope(method.Scope))] : [];
        if(!inBody)
        {
            method.ParametersList.Add(new Parameter("value", new ConstructedType(container, [parameter])));
        }

        var argument = HandBuiltModel.Class("Resource");
        argument.Modifiers = new MemberModifiers { Discipline = discipline };
        var at = HandBuiltModel.Node();
        var call = Call(parameter, argument, at);

        var findings = FindViolations(uses, new TypeInterner(), [call]);

        if(discipline == SubstructuralDiscipline.None)
        {
            Assert.Empty(findings);
            return;
        }

        var (node, violation) = Assert.Single(findings);
        Assert.Same(at, node);
        Assert.Same(container, violation.Container.Definition);
        Assert.Same(argument, Assert.Single(violation.Container.TypeArguments));
        Assert.Equal("Stored", violation.Slot);
        Assert.Equal(discipline, violation.Held);
    }

    [Theory]
    [InlineData(SubstructuralDiscipline.Relevant)]
    [InlineData(SubstructuralDiscipline.None)]
    public void ATypeClosingReachesStorageNamedOnlyInAMethodSignature(SubstructuralDiscipline discipline)
    {
        var container = Cell();
        var outer = HandBuiltModel.Class("Outer<>");
        var parameter = DeclarationFragments.Parameter(outer, outer.Scope, "T");
        _ = DeclarationFragments.Method(outer, "Take", HandBuiltModel.Struct("Void"), new ConstructedType(container, [parameter]));
        var argument = HandBuiltModel.Class("Resource");
        argument.Modifiers = new MemberModifiers { Discipline = discipline };
        var at = HandBuiltModel.Node();

        var findings = FindViolations([new TypeClosing(outer, [argument], null, at, null)], new TypeInterner());

        if(discipline == SubstructuralDiscipline.None)
        {
            Assert.Empty(findings);
            return;
        }

        var (node, violation) = Assert.Single(findings);
        Assert.Same(at, node);
        Assert.Same(container, violation.Container.Definition);
    }

    [Theory]
    [InlineData("partly-open", true)]
    [InlineData("constrained", true)]
    [InlineData("unconstrained", false)]
    [InlineData("alias", true)]
    public void AnOpenClosingIsJudgedAtItsOwnSite(string shape, bool refused)
    {
        var pair = Pair();
        var (method, parameter) = GenericMethod(HandBuiltModel.Class("Program"), "Hold");
        var other = DeclarationFragments.Parameter(method, method.Scope, "U");
        var resource = Relevant();
        if(shape == "constrained")
        {
            other.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Relevant));
        }

        MistType closed = pair;
        if(shape == "alias")
        {
            var alias = new TypeAlias("PR", "Probe", new Scope(null), null, DeclarationFragments.At<TypeAliasDeclarationNode>());
            var x = DeclarationFragments.Parameter(alias, alias.Scope, "X");
            alias.AliasedType = new ConstructedType(pair, [x, DeclarationFragments.Parameter(alias, alias.Scope, "Y")]);
            closed = alias;
        }

        var at = HandBuiltModel.Node();
        var closing = new TypeClosing(closed, [parameter, shape is "partly-open" or "alias" ? resource : other], null, at, method.Scope);

        var findings = FindViolations([closing], new TypeInterner()).ToList();

        if(!refused)
        {
            Assert.Empty(findings);
            return;
        }

        var (node, violation) = Assert.Single(findings);
        Assert.Same(at, node);
        Assert.Same(pair, violation.Container.Definition);
        Assert.Same(parameter, violation.Container.TypeArguments[0]);
        Assert.Equal("Second", violation.Slot);
        Assert.Equal(SubstructuralDiscipline.Relevant, violation.Held);
    }

    [Fact]
    public void APartlyOpenCallIsJudgedWhereItClosesTheCallee()
    {
        var pair = Pair();
        var program = HandBuiltModel.Class("Program");
        var (make, first) = GenericMethod(program, "Make");
        var second = DeclarationFragments.Parameter(make, make.Scope, "B");
        var (hold, parameter) = GenericMethod(program, "Hold");
        var at = HandBuiltModel.Node(30);
        var call = new MemberClosing(make.Scope, TypeSubstitution.ForMethod(make, [parameter, Relevant()]), at, hold.Scope);

        var findings = FindViolations([new TypeClosing(pair, [first, second], null, HandBuiltModel.Node(10), make.Scope)], new TypeInterner(), [call]).ToList();

        var (node, violation) = Assert.Single(findings);
        Assert.Same(at, node);
        Assert.Same(parameter, violation.Container.TypeArguments[0]);
        Assert.Equal("Second", violation.Slot);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AClosingOfAnOpenFormRefusedWhereWrittenIsNotRefusedAgain(bool callFirst)
    {
        var pair = Pair();
        var (hold, parameter) = GenericMethod(HandBuiltModel.Class("Program"), "Hold");
        var written = HandBuiltModel.Node(callFirst ? 30 : 10);
        var closing = new TypeClosing(pair, [parameter, Relevant()], null, written, hold.Scope);
        var call = new MemberClosing(hold.Scope, TypeSubstitution.ForMethod(hold, [HandBuiltModel.Struct("Int32")]), HandBuiltModel.Node(callFirst ? 10 : 30));

        var (node, violation) = Assert.Single(FindViolations([closing], new TypeInterner(), [call]));

        Assert.Same(written, node);
        Assert.Same(parameter, violation.Container.TypeArguments[0]);
    }

    [Fact]
    public void ACallThatForwardsAGenericArgumentChecksTheStorageAtTheClosingCall()
    {
        var container = Cell();
        var owner = HandBuiltModel.Class("Program");
        var (store, stored) = GenericMethod(owner, "Store");
        var (forward, forwarded) = GenericMethod(owner, "Forward");
        var use = new TypeClosing(container, [stored], null, HandBuiltModel.Node(), new BodyScope(store.Scope));
        var resource = HandBuiltModel.Class("Resource");
        resource.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant };
        var at = HandBuiltModel.Node();
        MemberClosing[] calls =
        [
            Call(stored, forwarded, HandBuiltModel.Node(), new BodyScope(forward.Scope)),
            Call(forwarded, resource, at),
        ];

        var finding = Assert.Single(FindViolations([use], new TypeInterner(), calls));

        Assert.Same(at, finding.Node);
        Assert.Same(resource, Assert.Single(finding.Violation.Container.TypeArguments));
    }

    [Fact]
    public void ARecursiveMethodCanForwardAnArgumentThroughMultiplePositionsBeforeItReachesStorage()
    {
        var container = Cell();
        var owner = HandBuiltModel.Class("Program");
        var (method, first) = GenericMethod(owner, "Forward");
        var second = DeclarationFragments.Parameter(method, method.Scope, "U");
        var third = DeclarationFragments.Parameter(method, method.Scope, "V");
        var use = new TypeClosing(container, [first], null, HandBuiltModel.Node(), new BodyScope(method.Scope));
        var plain = HandBuiltModel.Struct("Int32");
        var resource = HandBuiltModel.Class("Resource");
        resource.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant };
        var at = HandBuiltModel.Node();
        MemberClosing[] calls =
        [
            new(method.Scope, TypeSubstitution.ForMethod(method, [second, third, third]), HandBuiltModel.Node(), method.Scope),
            new(method.Scope, TypeSubstitution.ForMethod(method, [plain, plain, resource]), at),
        ];

        var finding = Assert.Single(FindViolations([use], new TypeInterner(), calls));

        Assert.Same(at, finding.Node);
        Assert.Same(resource, Assert.Single(finding.Violation.Container.TypeArguments));
    }

    [Fact]
    public void ARecursiveMethodMayGrowAnOrdinaryArgumentWithoutIntroducingIncompatibleStorage()
    {
        var container = Cell();
        var owner = HandBuiltModel.Class("Program");
        var (method, parameter) = GenericMethod(owner, "Grow");
        var wrapper = HandBuiltModel.Class("Wrapper<>");
        _ = DeclarationFragments.Parameter(wrapper, wrapper.Scope, "T");
        var plain = HandBuiltModel.Struct("Int32");
        var use = new TypeClosing(container, [parameter], null, HandBuiltModel.Node(), method.Scope);
        MemberClosing[] calls =
        [
            Call(parameter, new ConstructedType(wrapper, [parameter]), HandBuiltModel.Node(), method.Scope),
            Call(parameter, plain, HandBuiltModel.Node()),
        ];

        Assert.Empty(FindViolations([use], new TypeInterner(), calls));
    }

    private static ClassType Cell()
    {
        var cell = HandBuiltModel.Class("Cell<>");
        AddStorage(cell, "Stored", DeclarationFragments.Parameter(cell, cell.Scope, "T"), property: false);
        return cell;
    }

    private static ClassType Pair()
    {
        var pair = HandBuiltModel.Class("Pair<,>");
        AddStorage(pair, "First", DeclarationFragments.Parameter(pair, pair.Scope, "A"), property: false);
        AddStorage(pair, "Second", DeclarationFragments.Parameter(pair, pair.Scope, "B"), property: false);
        return pair;
    }

    private static ClassType Relevant()
    {
        var resource = HandBuiltModel.Class("Resource");
        resource.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant };
        return resource;
    }

    private static (Method Method, TypeParameter Parameter) GenericMethod(MemberType owner, string name)
    {
        var method = DeclarationFragments.Method(owner, name, HandBuiltModel.Struct("Void"));
        var parameter = DeclarationFragments.Parameter(method, method.Scope, "T");
        parameter.DeclaringMethod = method;
        return (method, parameter);
    }

    private static MemberClosing Call(TypeParameter parameter, IMistType argument, Storm.Runtime.SyntaxNode node, Scope? boundIn = null)
    {
        return new MemberClosing(parameter.DeclaringMethod!.Scope, TypeSubstitution.ForParameters([parameter], [argument]), node, boundIn);
    }

    private static IEnumerable<ClosedContainment.Violation> ForwardThroughUnionRecursion(IMistType firstArgument, IMistType secondArgument, IMistType thirdArgument)
    {
        var node = HandBuiltModel.Class("Node<,,>");
        var first = DeclarationFragments.Parameter(node, node.Scope, "First");
        var second = DeclarationFragments.Parameter(node, node.Scope, "Second");
        var third = DeclarationFragments.Parameter(node, node.Scope, "Third");
        AddStorage(node, "Next", new ConstructedType(node, [new UnionType([first, second]), new UnionType([second, third]), third]), property: false);
        AddStorage(node, "Value", first, property: false);
        var closed = new ConstructedType(node, [firstArgument, secondArgument, thirdArgument]);

        return ReachStorageViolations(closed);
    }
}