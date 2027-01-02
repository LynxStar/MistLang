using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class ClosingRecordTests
{
    private readonly ConstraintClosureRegistry registry = new();
    private readonly ClassType integer = HandBuiltModel.Class("Int32");
    private readonly ClassType widget = HandBuiltModel.Class("Widget");
    private readonly ClassType outer = HandBuiltModel.Class("Outer<>");
    private readonly TypeParameter outerItem;
    private readonly ConstructedType closedOuter;

    public ClosingRecordTests()
    {
        outerItem = DeclarationFragments.Parameter(outer, outer.Scope, "O");
        closedOuter = new ConstructedType(outer, [integer]);
    }

    [Theory]
    [InlineData("marked", nameof(ClosingSite.Conformance))]
    [InlineData("qualifier", nameof(ClosingSite.Written))]
    [InlineData("other", nameof(ClosingSite.Written))]
    public void OnlyTheMarkedNameCarriesTheSite(string name, string expected)
    {
        var site = Enum.Parse<ClosingSite>(expected);
        var (marked, other) = (HandBuiltModel.Node(), HandBuiltModel.Node());
        registry.MarkSite(marked, ClosingSite.ImplementsList, integer);
        registry.MarkSite(marked, ClosingSite.Conformance, widget);

        registry.RecordType(outer, [widget], name == "other" ? other : marked, isQualifier: name == "qualifier");

        var type = Assert.Single(registry.TypeClosings);
        var argument = Assert.Single(registry.Closings);
        Assert.Equal((site, site), (type.Site, argument.Site));
        Assert.Same(site == ClosingSite.Written ? null : widget, type.Subject);
        Assert.Same(type.Subject, argument.Subject);
    }

    [Theory]
    [InlineData("failed", false, 0)]
    [InlineData("failed", true, 1)]
    [InlineData("none", false, 0)]
    [InlineData("none", true, 1)]
    [InlineData("one resolved", false, 1)]
    [InlineData("one too many", false, 1)]
    public void AnApplicationIsKeptUnlessNothingInItResolved(string arguments, bool isNested, int kept)
    {
        IMistType[] written = arguments switch
        {
            "failed" => [ErrorType.Instance],
            "none" => [],
            "one too many" => [widget, integer, widget],
            _ => [ErrorType.Instance, widget],
        };
        var pair = HandBuiltModel.Class("Pair<,>");
        _ = DeclarationFragments.Parameter(pair, pair.Scope, "A");
        _ = DeclarationFragments.Parameter(pair, pair.Scope, "B");

        registry.RecordType(pair, written, HandBuiltModel.Node(), isNested ? closedOuter : null);

        Assert.Equal(kept, registry.TypeClosings.Count);
        Assert.Equal(written.Take(2), registry.Closings.Select(closing => closing.Argument));
        Assert.Equal(pair.TypeParametersList.Take(written.Length), registry.Closings.Select(closing => closing.Parameter));
    }

    [Theory]
    [InlineData("class", true, true)]
    [InlineData("alias", true, false)]
    [InlineData("newtype", false, true)]
    public void ADeclarationIsClosedWithItsEncloserWhereItReadsOne(string kind, bool readsEncloser, bool suppliesWitness)
    {
        MistType definition = kind switch
        {
            "class" => HandBuiltModel.Class("Inner<>"),
            "alias" => new TypeAlias("Inner<>", "Probe", outer.Scope, null, new TypeAliasDeclarationNode()),
            _ => HandBuiltModel.Newtype("Inner<>", integer),
        };
        var item = DeclarationFragments.Parameter((IHasTypeParameters)definition, definition.Scope, "T");
        item.ConstraintsList.Add(new ConstructorConstraint([outerItem]));
        var scope = new Scope(null);

        registry.RecordType(definition, [widget], HandBuiltModel.Node(), closedOuter, scope);

        var closing = Assert.Single(registry.Closings);
        Assert.Same(widget, closing.Closing.Bindings[item]);
        Assert.Equal(readsEncloser, closing.Closing.Bindings.ContainsKey(outerItem));
        Assert.Same(scope, closing.BoundIn);
        Assert.Same(closedOuter, Assert.Single(registry.TypeClosings).Enclosing);
        Assert.Equal(suppliesWitness ? [readsEncloser ? integer : outerItem] : [], registry.Closures.SelectMany(closure => closure.Closed));
    }

    [Fact]
    public void AnEnumIsKeptOnlyAsAnApplicationAndASlotNotAtAll()
    {
        var level = HandBuiltModel.Enum("Level", integer);
        var slot = new TypeSlot("Held<>", 0, outer.Scope, null);
        slot.TypeParametersList.Add(new TypeParameter("T", 0, slot.Scope, null));

        registry.RecordType(level, [], HandBuiltModel.Node(), closedOuter);
        registry.RecordType(slot, [widget], HandBuiltModel.Node(), closedOuter);

        Assert.Same(level, Assert.Single(registry.TypeClosings).Definition);
        Assert.Empty(registry.Closings);
    }

    [Fact]
    public void AnApplicationIsRecordedAgainstTheDefinitionItsStorageProjects()
    {
        var plain = HandBuiltModel.Class("Plain<>");
        var plainItem = DeclarationFragments.Parameter(plain, plain.Scope, "T");
        var list = HandBuiltModel.Class("List<>");
        list.TypeParametersList.Add(new TypeParameter("T", 0, list.Scope, list) { ProjectedOwnership = OwnershipKind.Owned });
        list.StorageProjections.Add(OwnershipKind.Unrestricted, plain);
        var shared = HandBuiltModel.Class("Shared");
        shared.Modifiers = shared.Modifiers with { Discipline = SubstructuralDiscipline.Relevant };
        var scope = new Scope(null);
        var alias = new TypeAlias("Alias", "Probe", scope, null, new TypeAliasDeclarationNode());

        _ = registry.BindSubstitutionTarget(alias, scope, null, () =>
        {
            registry.RecordType(list, [shared], HandBuiltModel.Node(), boundIn: scope);
            return integer;
        });

        Assert.Same(plain, Assert.Single(registry.TypeClosings).Definition);
        var closing = Assert.Single(registry.Closings);
        Assert.Same(plainItem, closing.Parameter);
        Assert.Same(shared, closing.Argument);
        Assert.Same(plain, Assert.IsType<ConstructedType>(Assert.Single(alias.SubstitutionApplications).Type).Definition);
    }

    [Fact]
    public void ATargetKeepsTheApplicationsWrittenInItsOwnScopeAndMarksTheWholeOne()
    {
        var (scope, elsewhere) = (new Scope(null), new Scope(null));
        var (target, part) = (HandBuiltModel.Node(), HandBuiltModel.Node());
        var alias = new TypeAlias("Alias", "Probe", scope, null, new TypeAliasDeclarationNode());
        var composite = new TupleType([integer]);

        var bound = registry.BindSubstitutionTarget(alias, scope, target, () =>
        {
            registry.RecordType(outer, [widget], target, closedOuter, scope, isQualifier: true);
            registry.RecordType(outer, [widget], part, boundIn: scope);
            registry.RecordType(outer, [widget], part, boundIn: elsewhere);
            registry.RecordSubstitutionTargetComposite(composite, scope);
            registry.RecordSubstitutionTargetComposite(composite, elsewhere);
            registry.RecordType(outer, [widget], target, boundIn: scope);
            return integer;
        });
        registry.RecordType(outer, [widget], target, boundIn: scope);
        registry.RecordSubstitutionTargetComposite(composite, scope);

        Assert.Same(integer, bound);
        Assert.Equal([false, false, false, true], alias.SubstitutionApplications.Select(application => application.IsTarget));
        Assert.Same(closedOuter, Assert.IsType<ConstructedType>(alias.SubstitutionApplications[0].Type).Enclosing);
        Assert.Same(composite, alias.SubstitutionApplications[2].Type);
    }

    [Fact]
    public void ATargetThatFailsToBindLeavesItsScopeFreeAndTheDeclarationUnchanged()
    {
        var scope = new Scope(null);
        var alias = new TypeAlias("Alias", "Probe", scope, null, new TypeAliasDeclarationNode());

        _ = Assert.Throws<InvalidOperationException>(() => registry.BindSubstitutionTarget(alias, scope, null, () =>
        {
            registry.RecordSubstitutionTargetComposite(widget, scope);
            _ = Assert.Throws<ArgumentException>(() => registry.BindSubstitutionTarget(alias, scope, null, () => integer));
            throw new InvalidOperationException();
        }));

        Assert.Empty(alias.SubstitutionApplications);
        _ = registry.BindSubstitutionTarget(alias, scope, null, () => integer);
        Assert.Empty(alias.SubstitutionApplications);
    }

    [Theory]
    [InlineData("inside", "M O")]
    [InlineData("beside", "O")]
    [InlineData("nowhere", "")]
    public void AMemberForwardsTheParametersOfTheDeclarationsAroundBothItAndItsUse(string use, string forwarded)
    {
        var method = new MemberScope(outer.Scope);
        method.DeclareType("M", new TypeParameter("M", 0, method, null));
        var local = new MemberScope(new BodyScope(method));
        local.DeclareType("L", new TypeParameter("L", 0, local, null));
        Scope? boundIn = use switch
        {
            "inside" => new BodyScope(local),
            "beside" => new BodyScope(outer.Scope),
            _ => null,
        };
        var own = TypeSubstitution.ForParameters(local.TypeParameters, [widget]);

        registry.RecordMember(local, own, HandBuiltModel.Node(), boundIn, hasAdaptedStorage: true);

        var closing = Assert.Single(registry.MemberClosings);
        Assert.Same(local, closing.Target);
        Assert.Same(boundIn, closing.BoundIn);
        Assert.True(closing.HasAdaptedStorage);
        Assert.Equal($"{forwarded} L".Trim(), string.Join(" ", closing.Substitution.Bindings.Keys.Select(parameter => parameter.Name)));
        Assert.Same(widget, closing.Substitution.Bindings[local.TypeParameters[0]]);
    }

    [Fact]
    public void AnExtensionBlockForwardsItsParametersAndTheUsesOwnClosingWins()
    {
        var block = new ExtensionBlock("self", "", new ExtensionScope(null), null);
        var item = DeclarationFragments.Parameter(block, block.Scope, "B");
        var member = new MemberScope(block.Scope);

        registry.RecordMember(member, TypeSubstitution.Empty, HandBuiltModel.Node(), member);
        registry.RecordMember(member, TypeSubstitution.ForParameters([item], [widget]), HandBuiltModel.Node(), member);

        Assert.Equal([item, widget], registry.MemberClosings.Select(closing => closing.Substitution.Bindings[item]));
    }

    [Fact]
    public void AMemberClosedWithNothingResolvedIsNotKept()
    {
        var pair = HandBuiltModel.Class("Pair<,>");
        _ = DeclarationFragments.Parameter(pair, pair.Scope, "A");
        _ = DeclarationFragments.Parameter(pair, pair.Scope, "B");
        var member = new MemberScope(pair.Scope);
        var at = HandBuiltModel.Node();

        registry.RecordMember(null, TypeSubstitution.ForReceiver(closedOuter), at, null);
        registry.RecordMember(member, TypeSubstitution.Empty, at, null);
        registry.RecordMember(member, TypeSubstitution.ForParameters(pair.TypeParametersList, [ErrorType.Instance, ErrorType.Instance]), at, null);
        Assert.Empty(registry.MemberClosings);

        registry.RecordMember(member, TypeSubstitution.ForParameters(pair.TypeParametersList, [ErrorType.Instance, widget]), at, null);
        Assert.False(Assert.Single(registry.MemberClosings).HasAdaptedStorage);
    }

    [Theory]
    [InlineData("field", "Int32")]
    [InlineData("property", "Int32")]
    [InlineData("extension", "Int32")]
    [InlineData("closed extension", "Widget")]
    [InlineData("type", null)]
    public void StorageIsRecordedUnderTheClosingItIsReadWith(string kind, string? expected)
    {
        var (fieldScope, propertyScope, boundIn) = (new MemberScope(null), new MemberScope(null), new Scope(null));
        var property = new Property("Size", integer, DeclarationFragments.Public) { Scope = propertyScope };
        var block = new ExtensionBlock("self", "", new ExtensionScope(null), null);
        LookupResult found = kind switch
        {
            "field" => new FieldResult(new Field("size", integer, OwnershipKind.Unrestricted, DeclarationFragments.Public) { Scope = fieldScope }, outer, []),
            "property" => new PropertyResult(property, outer, []),
            "extension" => new ExtensionPropertyResult(property, block),
            "closed extension" => new ExtensionPropertyResult(property, block, TypeSubstitution.ForParameters([outerItem], [widget])),
            _ => new TypeResult(outer),
        };

        registry.RecordStorageMember(found, TypeSubstitution.ForReceiver(closedOuter), HandBuiltModel.Node(), boundIn);

        Assert.Equal(expected is null ? [] : [expected], registry.MemberClosings.Select(closing => closing.Substitution.Bindings[outerItem].Name));
        Assert.All(registry.MemberClosings, closing => Assert.Same(kind == "field" ? fieldScope : propertyScope, closing.Target));
        Assert.All(registry.MemberClosings, closing => Assert.Same(boundIn, closing.BoundIn));
    }

    [Fact]
    public void AMethodIsClosedByItsBlockAndThenItsCallAndAdaptedStorageIsAUseOfItsOwn()
    {
        var scope = new MemberScope(null);
        var method = new Method("Map", integer, [], DeclarationFragments.Public)
        {
            Scope = scope,
            BlockClosing = TypeSubstitution.ForReceiver(closedOuter),
        };
        var item = BindingFragments.Parameter(method, "M");
        item.ConstraintsList.Add(new ConstructorConstraint([outerItem]));
        var node = HandBuiltModel.Node();
        registry.MarkSite(node, ClosingSite.ConstraintBound, widget);
        var storage = new ConstructedType(outer, [widget], closedOuter);

        registry.RecordMethod(method, [widget], TypeSubstitution.ForParameters([item], [widget]), node, scope, storage);

        var adapted = Assert.Single(registry.TypeClosings);
        Assert.Same(outer, adapted.Definition);
        Assert.Same(storage.TypeArguments, adapted.Arguments);
        Assert.Same(closedOuter, adapted.Enclosing);
        Assert.Equal((ClosingSite.Written, scope), (adapted.Site, adapted.BoundIn));
        Assert.True(Assert.Single(registry.MemberClosings).HasAdaptedStorage);
        var argument = Assert.Single(registry.Closings);
        Assert.Equal((ClosingSite.ConstraintBound, widget), (argument.Site, argument.Subject));
        Assert.Null(argument.Filling);
        Assert.Same(integer, Assert.Single(Assert.Single(registry.Closures).Closed));
    }

    [Theory]
    [InlineData("generic", "IKind<Int32>")]
    [InlineData("plain", "IKind")]
    [InlineData("no body", null)]
    [InlineData("no conformer", null)]
    [InlineData("no slot", null)]
    [InlineData("on a class", null)]
    public void ADefaultIsFilledByItsConformerOnlyWhereItsConstraintNamesAnAppliedSlot(string shape, string? expected)
    {
        var kind = new AbstractType(shape == "generic" ? "IKind<>" : "IKind", "", new Scope(null), null, null);
        if(shape == "generic")
        {
            _ = DeclarationFragments.Parameter(kind, kind.Scope, "K");
        }

        var slot = new TypeSlot("Held<>", 0, kind.Scope, kind);
        slot.TypeParametersList.Add(new TypeParameter("TItem", 0, slot.Scope, null));
        kind.TypeSlotsList.Add(slot);
        var method = new Method("Make", integer, [], DeclarationFragments.Public)
        {
            Scope = new MemberScope(kind.Scope),
            DeclaringType = shape == "on a class" ? outer : kind,
            Body = shape == "no body" ? null : HandBuiltModel.Block(),
        };
        var item = BindingFragments.Parameter(method, "M");
        item.ConstraintsList.Add(new ConstructorConstraint([integer, shape == "no slot" ? integer : new ConstructedType(slot, [integer])]));
        var closing = TypeSubstitution.ForParameters([.. kind.TypeParametersList, item], [.. kind.TypeParametersList.Select(_ => integer), widget]);

        registry.RecordMethod(method, [item], closing, HandBuiltModel.Node(), source: shape == "no conformer" ? item : widget);

        var filling = Assert.Single(registry.OpenClosings).Filling;
        Assert.Equal(expected, filling?.Closing.Name);
        Assert.Same(expected is null ? null : widget, filling?.Conformer);
    }

    [Fact]
    public void AnAliasJoinsEveryWitnessOfItsTargetToTheOneAlreadyRecorded()
    {
        var made = HandBuiltModel.Class("Made<,>");
        var (first, second) = (DeclarationFragments.Parameter(made, made.Scope, "T"), DeclarationFragments.Parameter(made, made.Scope, "U"));
        first.ConstraintsList.Add(new ConstructorConstraint([integer]));
        second.ConstraintsList.Add(new ConstructorConstraint([integer]));
        var generic = new TypeAlias("Generic<>", "Probe", new Scope(null), null, new TypeAliasDeclarationNode());
        generic.AliasedType = new ConstructedType(made, [DeclarationFragments.Parameter(generic, generic.Scope, "G"), integer]);
        var named = new TypeAlias("Named", "Probe", new Scope(null), null, new TypeAliasDeclarationNode());
        var unresolved = new TypeAlias("Unresolved", "Probe", new Scope(null), null, new TypeAliasDeclarationNode());
        var (direct, later) = (HandBuiltModel.Node(), HandBuiltModel.Node());
        var closures = registry.Closures;

        registry.RecordType(made, [widget, widget], direct);
        registry.RecordType(made, [widget, widget], later);
        Assert.Equal([first, second], Assert.Single(closures).Parameters);

        registry.RecordType(generic, [widget], later);
        registry.RecordType(named, [], later);
        registry.RecordType(named, [], direct);
        registry.RecordType(unresolved, [], direct);
        named.AliasedType = new ConstructedType(made, [integer, outer]);

        Assert.Equal(["Widget", "Int32", "Outer<>"], closures.Select(closure => closure.TypeArgument.Name));
        Assert.Equal([direct, later, later], closures.Select(closure => closure.Node));
        Assert.Equal([first, second, first], closures.First().Parameters);
        Assert.Equal([second, first], closures.ElementAt(1).Parameters);
    }

    [Fact]
    public void ANestedAliasWithoutParametersSuppliesTheWitnessItsEncloserCloses()
    {
        var made = HandBuiltModel.Class("Made<>");
        DeclarationFragments.Parameter(made, made.Scope, "T").ConstraintsList.Add(new ConstructorConstraint([widget]));
        var nested = new TypeAlias("Nested", "Probe", outer.Scope, outer, new TypeAliasDeclarationNode()) { AliasedType = new ConstructedType(made, [outerItem]) };

        registry.RecordType(nested, [], HandBuiltModel.Node(), closedOuter);

        Assert.Same(integer, Assert.Single(registry.Closures).TypeArgument);
    }

    [Fact]
    public void AnAbsorbedTrialFollowsItsParentAndNeitherSeesTheOthersLaterRecords()
    {
        var made = HandBuiltModel.Class("Made<,>");
        var (first, second) = (DeclarationFragments.Parameter(made, made.Scope, "T"), DeclarationFragments.Parameter(made, made.Scope, "U"));
        first.ConstraintsList.Add(new ConstructorConstraint([integer]));
        second.ConstraintsList.Add(new ConstructorConstraint([integer]));
        var alias = new TypeAlias("Named", "Probe", new Scope(null), null, new TypeAliasDeclarationNode()) { AliasedType = new ConstructedType(made, [outer, outerItem]) };
        var (before, during, shared) = (HandBuiltModel.Node(), HandBuiltModel.Node(), HandBuiltModel.Node());
        var member = new MemberScope(null);
        var trial = new ConstraintClosureRegistry();
        registry.MarkSite(shared, ClosingSite.ImplementsList, integer);
        registry.RecordType(made, [widget, outerItem], before);
        registry.RecordType(alias, [], before);
        registry.RecordMember(member, TypeSubstitution.ForReceiver(closedOuter), before, null);
        trial.MarkSite(shared, ClosingSite.Conformance, widget);
        trial.RecordType(made, [widget, widget], during);
        trial.RecordType(made, [integer, outerItem], during);
        trial.RecordType(alias, [], during);
        trial.RecordMember(member, TypeSubstitution.ForReceiver(closedOuter), during, null);
        var (types, members, closings, open) = (registry.TypeClosings, registry.MemberClosings, registry.Closings, registry.OpenClosings);

        _ = Assert.Single(types);
        registry.Absorb(trial);
        trial.RecordType(made, [widget, outerItem], during);
        registry.RecordType(made, [widget, outerItem], shared);

        Assert.Equal([before, during, during, shared], types.Select(closing => closing.Node));
        Assert.Equal([before, during], members.Select(closing => closing.Node));
        Assert.Equal([before, during, during, during, shared], closings.Select(closing => closing.Node));
        Assert.Equal([before, during, shared], open.Select(closing => closing.Node));
        Assert.Equal(ClosingSite.Conformance, types[3].Site);
        Assert.Equal(["Widget", "Int32", "Outer<>"], registry.Closures.Select(closure => closure.TypeArgument.Name));
        Assert.Equal([before, during, before], registry.Closures.Select(closure => closure.Node));
        Assert.Equal([first, second], registry.Closures.First().Parameters);
        Assert.Equal(3, trial.TypeClosings.Count);
        Assert.Same(types[1], trial.TypeClosings[0]);
    }

    [Fact]
    public void AnOpenClosingIsStampableFromWhenItsParameterIs()
    {
        var plain = HandBuiltModel.Class("Plain<>");
        DeclarationFragments.Parameter(plain, plain.Scope, "T").ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Class));
        var gate = HandBuiltModel.Class("Gate<>");
        var item = DeclarationFragments.Parameter(gate, gate.Scope, "T");
        var stampable = registry.StampableOpenClosings;
        registry.RecordType(plain, [outerItem], HandBuiltModel.Node());
        registry.RecordType(gate, [outerItem], HandBuiltModel.Node());
        Assert.Empty(stampable);

        item.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Class));
        item.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Stampable));

        Assert.Same(item, Assert.Single(stampable).Parameter);
    }
}