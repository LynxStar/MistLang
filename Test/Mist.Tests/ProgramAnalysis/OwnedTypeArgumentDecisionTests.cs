using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis;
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

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class OwnedTypeArgumentDecisionTests
{
    private readonly OwnedTypeArgumentShapes s = new();

    [Theory]
    [InlineData("int")]
    [InlineData("string")]
    [InlineData("ordinary-class")]
    [InlineData("relevant-class")]
    [InlineData("optional-int")]
    [InlineData("unconstrained-parameter")]
    [InlineData("relevant-parameter")]
    [InlineData("alias-placeholder")]
    public void AnUnconstrainedSlotAdmitsWhatIsNoOwnedValue(string argument)
    {
        Assert.Null(Slot(s.ListParameter, s.Of(argument)));
    }

    [Theory]
    [InlineData("engine")]
    [InlineData("unmodified-subclass")]
    [InlineData("optional-engine")]
    [InlineData("engine-tuple")]
    [InlineData("token")]
    [InlineData("owned-parameter")]
    [InlineData("linear-parameter")]
    [InlineData("affine")]
    [InlineData("valuetask-parameter")]
    public void AnUnconstrainedSlotRefusesAnOwnedValue(string argument)
    {
        Assert.Equal("MIST0536", Slot(s.ListParameter, s.Of(argument))?.Descriptor.Number.Value);
    }

    [Theory]
    [InlineData(new[] { "engine", "int" }, true)]
    [InlineData(new[] { "int", "engine" }, true)]
    [InlineData(new[] { "int", "string", "token" }, true)]
    [InlineData(new[] { "optional-engine" }, true)]
    [InlineData(new[] { "owned-parameter", "int" }, true)]
    [InlineData(new[] { "int", "string" }, false)]
    [InlineData(new string[0], false)]
    public void APackIsAnUnconstrainedParameterAtEveryPosition(string[] arguments, bool refused)
    {
        var pack = new TypeParameter("TArgs", 0, new Scope(null), null) { PackKind = TypePackKind.Unbracketed, IsDependent = true };
        var closing = new LiftedType(UnknownType.Instance, new TypePackValue([.. arguments.Select(s.Of)]));

        var refusals = OwnedTypeArguments.Elements(pack, closing).Select(element => Slot(pack, element)).OfType<TypeArgumentRefusal>().ToList();

        Assert.Equal(refused, refusals.Count > 0);
        Assert.All(refusals, refusal => Assert.Equal("MIST0536", refusal.Descriptor.Number.Value));
    }

    [Theory]
    [InlineData("token")]
    [InlineData("linear-parameter")]
    public void ARelevantOnlySlotIsOrdinaryAndRefusesALinearArgument(string argument)
    {
        Assert.Equal("MIST0536", Slot(s.RelevantParameter, s.Of(argument))?.Descriptor.Number.Value);
    }

    [Theory]
    [InlineData("engine")]
    [InlineData("token")]
    [InlineData("list")]
    public void AnOwnedConstrainedSlotIsLeftToTheConstraint(string argument)
    {
        Assert.Null(Slot(s.BoxParameter, s.Of(argument)));
    }

    [Theory]
    [InlineData("ImplementsList", "engine", true)]
    [InlineData("Conformance", "engine", true)]
    [InlineData("ImplementsList", "ordinary-class", false)]
    [InlineData("Conformance", "ordinary-class", false)]
    [InlineData("Written", "engine", false)]
    public void AnAbstractOverAnOwnedValueIsAdmittedOnlyInAnOwnedTypesImplementsList(string written, string implementer, bool admitted)
    {
        var site = Enum.Parse<ClosingSite>(written);
        var closing = new TypeArgumentClosing(s.FooParameter, s.Engine, HandBuiltModel.Node(), TypeSubstitution.Empty, Site: site, Subject: (MistType)s.Of(implementer));

        Assert.Equal(admitted, OwnedTypeArguments.Slot(closing, s.Engine, s.Clones) is null);
    }

    [Theory]
    [InlineData("a class's", true)]
    [InlineData("a method's", true)]
    [InlineData("one constrained owned", false)]
    [InlineData("an abstract type's", false)]
    [InlineData("the array's element", false)]
    [InlineData("ValueTask's result", false)]
    public void AParameterIsNeverOwnedOnlyWhereEveryClosingOfItIsRefusedAnOwnedValue(string declared, bool never)
    {
        var parameter = declared switch
        {
            "a class's" => s.ListParameter,
            "a method's" => (TypeParameter)s.Of("unconstrained-parameter"),
            "one constrained owned" => (TypeParameter)s.Of("owned-parameter"),
            "an abstract type's" => s.FooParameter,
            "the array's element" => s.Array.TypeParametersList[0],
            _ => s.ValueTaskParameter,
        };

        Assert.Equal(never, OwnedTypeArguments.NeverOwned(parameter, s.Clones));
    }

    [Fact]
    public void AConcreteBaseClosedWithAnOwnedValueIsRefusedEvenForAnOwnedImplementer()
    {
        var closing = new TypeArgumentClosing(s.BaseParameter, s.Engine, HandBuiltModel.Node(), TypeSubstitution.Empty, Site: ClosingSite.ImplementsList, Subject: s.Engine);

        Assert.Equal("MIST0536", OwnedTypeArguments.Slot(closing, s.Engine, s.Clones)?.Descriptor.Number.Value);
    }

    [Fact]
    public void OnlyTheSelfBoundOfAnOwnedParameterIsExempt()
    {
        var owned = (TypeParameter)s.Of("owned-parameter");
        var other = (TypeParameter)s.Of("unconstrained-parameter");
        var self = new TypeArgumentClosing(s.FooParameter, owned, HandBuiltModel.Node(), TypeSubstitution.Empty, Site: ClosingSite.ConstraintBound, Subject: owned);
        var foreign = self with { Subject = other };

        Assert.Null(OwnedTypeArguments.Slot(self, owned, s.Clones));
        Assert.Equal("MIST0536", OwnedTypeArguments.Slot(foreign, owned, s.Clones)?.Descriptor.Number.Value);
    }

    [Theory]
    [InlineData("engine", null)]
    [InlineData("token", null)]
    [InlineData("affine", null)]
    [InlineData("valuetask-parameter", null)]
    [InlineData("int", null)]
    [InlineData("void", null)]
    [InlineData("optional-engine", null)]
    [InlineData("owned-parameter", null)]
    [InlineData("alias-placeholder", null)]
    [InlineData("list", "MIST0537")]
    [InlineData("optional-list", "MIST0537")]
    [InlineData("unconstrained-parameter", "MIST0537")]
    public void AValueTaskResultMustBeHoldable(string argument, string? expected)
    {
        Assert.Equal(expected, Slot(s.ValueTaskParameter, s.Of(argument))?.Descriptor.Number.Value);
    }

    [Theory]
    [InlineData("string", null)]
    [InlineData("int", null)]
    [InlineData("shelf-parameter", "MIST0537")]
    [InlineData("list", "MIST0537")]
    [InlineData("unconstrained-parameter", "MIST0537")]
    [InlineData("engine", "MIST0536")]
    [InlineData("owned-parameter", "MIST0536")]
    public void AGenericOwnedTypesUnconstrainedSlotTakesOnlyAHoldableNonOwnedArgument(string argument, string? expected)
    {
        Assert.Equal(expected, Slot(s.ShelfParameter, s.Of(argument))?.Descriptor.Number.Value);
    }

    [Fact]
    public void AnUnconstrainedParameterOfAGenericOwnedTypeIsNotHoldableInsideItsValueTask()
    {
        Assert.Equal("MIST0537", Slot(s.ValueTaskParameter, new UnionType([s.ShelfParameter, s.Void]))?.Descriptor.Number.Value);
    }

    [Theory]
    [InlineData("box-parameter")]
    [InlineData("desk-parameter")]
    public void AConstrainedParameterOfAGenericOwnedTypeIsAnOwnedValueInItsOwnBody(string offered)
    {
        Assert.Equal("MIST0536", Slot(s.ListParameter, s.Of(offered))?.Descriptor.Number.Value);
    }

    [Fact]
    public void ADependentSlotIsNotAnOwnershipPosition()
    {
        var dependent = new TypeParameter("N", 0, new Scope(null), s.List) { IsDependent = true };

        Assert.Null(Slot(dependent, s.Engine));
    }

    [Fact]
    public void APackIsJudgedElementByElement()
    {
        var pack = new TypeParameter("TArgs", 0, new Scope(null), s.List) { PackKind = TypePackKind.Unbracketed };
        var closing = new TypeArgumentClosing(pack, new LiftedType(s.Int32, new TypePackValue([s.Int32, s.Engine])), HandBuiltModel.Node(), TypeSubstitution.Empty);
        var refusals = OwnedTypeArguments.Elements(pack, closing.Argument).Select(argument => OwnedTypeArguments.Slot(closing, argument, s.Clones)).OfType<TypeArgumentRefusal>();

        Assert.Equal("MIST0536", Assert.Single(refusals).Descriptor.Number.Value);
    }

    [Theory]
    [InlineData("int", "ArrayElement", null)]
    [InlineData("string", "ArrayElement", null)]
    [InlineData("ordinary-class", "ArrayElement", null)]
    [InlineData("relevant-class", "ArrayElement", null)]
    [InlineData("ref-struct", "ArrayElement", null)]
    [InlineData("engine", "ArrayElement", null)]
    [InlineData("optional-engine", "ArrayElement", null)]
    [InlineData("owned-parameter", "ArrayElement", null)]
    [InlineData("token", "ArrayElement", null)]
    [InlineData("optional-token", "ArrayElement", null)]
    [InlineData("affine", "ArrayElement", null)]
    [InlineData("linear-parameter", "ArrayElement", null)]
    [InlineData("token", "StackElement", "MIST0538")]
    [InlineData("engine", "FunctionParameter", "MIST0538")]
    [InlineData("engine", "FunctionResult", "MIST0538")]
    [InlineData("int", "FunctionResult", null)]
    [InlineData("ordinary-class", "StackElement", null)]
    [InlineData("ordinary-class", "FunctionParameter", null)]
    [InlineData("alias-placeholder", "ArrayElement", null)]
    [InlineData("spread-of-engine", "FunctionParameter", "MIST0538")]
    [InlineData("spread-of-token", "ArrayElement", null)]
    public void TheStoragePositionDeterminesWhichElementsItCanHold(string element, string written, string? expected)
    {
        var position = Enum.Parse<ElementPosition>(written);
        Assert.Equal(expected, OwnedTypeArguments.Element(s.Of(element), position, s.Clones)?.Descriptor.Number.Value);
    }

    public static TheoryData<string, SubstructuralDiscipline> ArrayElementCases
    {
        get
        {
            var cases = new TheoryData<string, SubstructuralDiscipline>();
            foreach(var shape in new[] { "struct", "ref-struct", "constructed-struct", "class", "type-parameter" })
            {
                foreach(var discipline in Enum.GetValues<SubstructuralDiscipline>())
                {
                    cases.Add(shape, discipline);
                }
            }

            return cases;
        }
    }

    [Theory]
    [MemberData(nameof(ArrayElementCases))]
    public void AnArrayCarriesItsElementDisciplineAndOnlyOwnsOwningElements(string shape, SubstructuralDiscipline discipline)
    {
        var element = shape == "type-parameter" ? Constrained(discipline) : new LifetimeFragments().DisciplinedValue(shape, discipline);
        var array = s.ArrayOf(element);

        Assert.Equal(discipline, OwnedTypes.DisciplineOf(array));
        Assert.Equal(OwnedTypes.IsOwnedValue(element, s.Clones), OwnedTypes.IsOwnedType(array, s.Clones));
    }

    [Theory]
    [InlineData("bag", "engine", "MIST0536")]
    [InlineData("bag", "int", null)]
    [InlineData("optional", "engine", null)]
    [InlineData("pending", "engine", null)]
    [InlineData("pending", "list", "MIST0537")]
    [InlineData("array", "engine", null)]
    [InlineData("action", "engine", "MIST0538")]
    [InlineData("clonable", "ordinary-class", null)]
    public void AnAliasIsJudgedByWhatItsUseExpandsTo(string alias, string argument, string? expected)
    {
        var definition = s.Alias(alias);
        var closing = Closing(definition, s.Of(argument));

        Assert.Equal(expected, OwnedTypeArguments.Expansion(definition, closing, s.Clones).SingleOrDefault()?.Descriptor.Number.Value);
    }

    [Theory]
    [InlineData("list", "engine", "MIST0536")]
    [InlineData("holder", "engine", "MIST0536")]
    [InlineData("holder", "token", "MIST0536")]
    [InlineData("holder", "int", null)]
    [InlineData("shelf", "list", "MIST0537")]
    [InlineData("shelf", "int", null)]
    [InlineData("holder-of-array", "engine", "MIST0536")]
    public void ANewtypeIsJudgedByWhatItsUseExpandsToWhetherItIsClonedOrNot(string newtype, string argument, string? expected)
    {
        var definition = s.Newtype(newtype);
        var closing = Closing(definition, s.Of(argument));

        Assert.Equal(expected, OwnedTypeArguments.Expansion(definition, closing, s.Clones).SingleOrDefault()?.Descriptor.Number.Value);
    }

    [Theory]
    [InlineData(true, null)]
    [InlineData(false, "MIST0536")]
    public void ATypeParameterANetMethodDeclaresTakesAnOwnedValueAsAMoveIntoNet(bool declaredByNet, string? expected)
    {
        var host = new ClassType("HashCode", "System", new Scope(null), null, null) { Modifiers = DeclarationFragments.Public };
        if(declaredByNet)
        {
            host.Assembly = MistAssembly.Ambient;
        }

        var method = DeclarationFragments.Method(host, "Combine", s.Int32);
        var parameter = new TypeParameter("T1", 0, new Scope(null), host) { DeclaringMethod = method };
        method.TypeParametersList.Add(parameter);

        Assert.Equal(expected, Slot(parameter, s.Engine)?.Descriptor.Number.Value);
    }

    [Theory]
    [InlineData("ImplementsList", null)]
    [InlineData("Written", "MIST0536")]
    public void AnAliasNamedInAnImplementsListKeepsTheExemption(string written, string? expected)
    {
        var site = Enum.Parse<ClosingSite>(written);
        var definition = s.Alias("clonable");
        var closing = Closing(definition, s.Engine) with { Site = site, Subject = s.Engine };

        Assert.Equal(expected, OwnedTypeArguments.Expansion(definition, closing, s.Clones).SingleOrDefault()?.Descriptor.Number.Value);
    }

    [Fact]
    public void ARefusalTheAliasDeclarationAlreadyCarriesIsNotRepeatedAtItsUse()
    {
        var definition = s.Alias("bag-of-engine");

        Assert.Empty(OwnedTypeArguments.Expansion(definition, Closing(definition, s.Engine), s.Clones));
    }

    [Theory]
    [InlineData("list-of-engine", true)]
    [InlineData("list-of-int", false)]
    [InlineData("optional-list-of-engine", true)]
    [InlineData("engine-array", false)]
    [InlineData("engine", false)]
    public void RefusesWithinFindsARefusedPositionInsideAType(string shape, bool refused)
    {
        var type = shape switch
        {
            "list-of-engine" => s.ListOf(s.Engine),
            "list-of-int" => s.ListOf(s.Int32),
            "optional-list-of-engine" => new UnionType([s.ListOf(s.Engine), s.Void]),
            "engine-array" => s.ArrayOf(s.Engine),
            _ => s.Engine,
        };

        Assert.Equal(refused, OwnedTypeArguments.RefusesWithin(type, s.Clones));
    }

    [Theory]
    [InlineData(false, "list", "MIST0537")]
    [InlineData(true, "list", null)]
    [InlineData(true, "engine", "MIST0536")]
    public void AnOwnedHostsMethodHasItsOwnGenericParameters(bool methodParameter, string argument, string? expected)
    {
        var method = DeclarationFragments.Method(s.Shelf, "Accept", s.Void);
        var parameter = methodParameter
            ? new TypeParameter("U", 0, method.Scope, s.Shelf) { DeclaringMethod = method }
            : s.ShelfParameter;

        Assert.Equal(expected, Slot(parameter, s.Of(argument))?.Descriptor.Number.Value);
    }

    [Fact]
    public void ATypeWithTheIntrinsicNameAloneDoesNotGetTheValueTaskException()
    {
        var definition = Assert.IsType<ClassType>(s.ValueTaskParameter.DeclaringType);
        definition.Modifiers = DeclarationFragments.Public;

        Assert.Equal("MIST0536", Slot(s.ValueTaskParameter, s.Engine)?.Descriptor.Number.Value);
    }

    [Theory]
    [InlineData("pack", "MIST0536")]
    [InlineData("function", "MIST0538")]
    [InlineData("indexed", "MIST0536")]
    public void AnAliasJudgesThePositionsIntroducedByAPack(string shape, string expected)
    {
        var alias = s.Alias("optional");
        var placeholder = alias.TypeParametersList[0];
        placeholder.PackKind = TypePackKind.Unbracketed;
        var spread = new SpreadType(placeholder);
        s.ListParameter.PackKind = TypePackKind.Unbracketed;
        alias.AliasedType = shape switch
        {
            "pack" => s.ListOf(new LiftedType(s.Int32, new TypePackValue([spread]))),
            "function" => new FunctionType([spread], s.Engine),
            _ => s.ListOf(new LiftedType(s.Int32, new TypePackValue([new PackElementType(placeholder, 1)]))),
        };
        var arguments = new LiftedType(s.Int32, new TypePackValue([s.Int32, s.Engine]));

        Assert.Equal(expected, Assert.Single(OwnedTypeArguments.Expansion(alias, Closing(alias, arguments), s.Clones)).Descriptor.Number.Value);
    }

    [Fact]
    public void DeepFiniteExpansionsAndTypesStillReachRefusedArguments()
    {
        var alias = s.Alias("bag");
        var type = alias.AliasedType!;
        var closed = s.ListOf(s.Engine);

        for(var depth = 0; depth < 12; depth++)
        {
            type = s.ListOf(type);
            closed = s.ListOf(closed);
        }

        alias.AliasedType = type;

        Assert.Equal("MIST0536", Assert.Single(OwnedTypeArguments.Expansion(alias, Closing(alias, s.Engine), s.Clones)).Descriptor.Number.Value);
        Assert.True(OwnedTypeArguments.RefusesWithin(closed, s.Clones));
    }

    [Theory]
    [InlineData("ImplementsList", null)]
    [InlineData("Written", "MIST0536")]
    public void AChainOfAliasesPreservesTheSiteOfItsOutermostType(string site, string? expected)
    {
        var alias = s.Alias("optional");
        alias.AliasedType = new ConstructedType(s.Alias("clonable"), [alias.TypeParametersList[0]]);

        var closing = Closing(alias, s.Engine) with { Site = Enum.Parse<ClosingSite>(site), Subject = s.Engine };

        Assert.Equal(expected, OwnedTypeArguments.Expansion(alias, closing, s.Clones).SingleOrDefault()?.Descriptor.Number.Value);
    }

    [Fact]
    public void AQualifiedAliasCanReadItsEnclosingTypeArgument()
    {
        var alias = s.Alias("optional");
        alias.AliasedType = s.ListOf(s.ListParameter);
        var closing = Closing(alias, s.Int32);
        closing = closing with { Closing = closing.Closing.With(s.ListParameter, s.Engine) };

        Assert.Equal("MIST0536", Assert.Single(OwnedTypeArguments.Expansion(alias, closing, s.Clones)).Descriptor.Number.Value);
    }

    [Theory]
    [InlineData("ImplementsList", "engine", false, new[] { "Qualifier" })]
    [InlineData("ImplementsList", "engine", true, new string[0])]
    [InlineData("ImplementsList", "int", false, new string[0])]
    [InlineData("Written", "engine", false, new[] { "Qualifier", "T" })]
    public void OnlyTheFinalAbstractTypeOfAnAliasChainCanUseTheImplementationExemption(
        string site, string argument, bool constrained, string[] refusedSlots)
    {
        var projection = s.Alias("clonable");
        var placeholder = Assert.Single(projection.TypeParametersList);
        var outer = new AbstractType("IOuter<>", "Probe", new Scope(null), null, null);
        var parameter = new TypeParameter("Qualifier", 0, outer.Scope, outer);
        outer.TypeParametersList.Add(parameter);
        if(constrained)
        {
            parameter.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Owned));
        }

        projection.SubstitutionApplications = [
            new SubstitutionTypeApplication(new ConstructedType(outer, [placeholder]), IsTarget: false),
            new SubstitutionTypeApplication(projection.AliasedType!, IsTarget: true),
        ];
        var chain = s.Alias("clonable");
        chain.AliasedType = projection.AliasedType;
        chain.SubstitutionApplications = [
            new SubstitutionTypeApplication(new ConstructedType(projection, [chain.TypeParametersList[0]]), IsTarget: true),
        ];
        var closing = Closing(chain, s.Of(argument)) with { Site = Enum.Parse<ClosingSite>(site), Subject = s.Engine };

        var refusals = OwnedTypeArguments.Expansion(chain, closing, s.Clones).ToList();

        Assert.All(refusals, refusal => Assert.Equal("MIST0536", refusal.Descriptor.Number.Value));
        Assert.Equal(refusedSlots, refusals.Select(refusal => Assert.IsType<NameValue>(refusal.Args[1]).Name));
    }

    [Theory]
    [InlineData(false, "engine", "MIST0536")]
    [InlineData(true, "engine", "MIST0538")]
    [InlineData(false, "int", null)]
    [InlineData(true, "int", null)]
    public void AnAliasChecksAnArgumentEvenWhenTheTargetDiscardsIt(bool function, string argument, string? expected)
    {
        var alias = s.Alias("optional");
        var placeholder = Assert.Single(alias.TypeParametersList);
        alias.AliasedType = s.FooParameter.DeclaringType;
        IMistType discarded = function ? new FunctionType([placeholder], s.Void) : new ConstructedType(s.FooParameter.DeclaringType!, [placeholder]);
        alias.SubstitutionApplications = [new SubstitutionTypeApplication(discarded, IsTarget: false)];
        var closing = Closing(alias, s.Of(argument)) with { Site = ClosingSite.ImplementsList, Subject = s.Engine };

        Assert.Equal(expected, OwnedTypeArguments.Expansion(alias, closing, s.Clones).SingleOrDefault()?.Descriptor.Number.Value);
    }

    [Theory]
    [InlineData("list", "engine", "MIST0536")]
    [InlineData("holder", "engine", "MIST0536")]
    [InlineData("list", "int", null)]
    [InlineData("holder", "int", null)]
    public void ANewtypeChecksAliasApplicationsErasedFromItsSource(string shape, string argument, string? expected)
    {
        var projection = s.Alias("bag");
        projection.AliasedType = s.List;
        projection.SubstitutionApplications = [
            new SubstitutionTypeApplication(s.ListOf(projection.TypeParametersList[0]), IsTarget: false),
        ];
        var newtype = s.Newtype(shape);
        Assert.IsAssignableFrom<DeclaredType>(newtype).SubstitutionApplications = [
            new SubstitutionTypeApplication(new ConstructedType(projection, [newtype.TypeParametersList[0]]), IsTarget: false),
        ];
        var closing = Closing(newtype, s.Of(argument));

        Assert.Equal(expected, OwnedTypeArguments.Expansion(newtype, closing, s.Clones).SingleOrDefault()?.Descriptor.Number.Value);
        Assert.Equal(expected is not null, OwnedTypeArguments.RefusesWithin(new ConstructedType((IMistType)newtype, [closing.Argument]), s.Clones));
    }

    [Theory]
    [InlineData("list", "owned-parameter", "Cannot close type parameter 'T' with the owned type 'U':")]
    [InlineData("shelf", "list", "Cannot close type parameter 'T' of 'Shelf' with 'List<int>':")]
    [InlineData("shelf", "unconstrained-parameter", "Cannot close type parameter 'T' of 'Shelf' with 'U':")]
    public void ASlotRefusalNamesTheArgumentTheParameterAndTheTypeThatHoldsIt(string slot, string argument, string expected)
    {
        var refusal = Slot(slot == "list" ? s.ListParameter : s.ShelfParameter, s.Of(argument));

        Assert.NotNull(refusal);
        Assert.StartsWith(expected, DiagnosticRenderer.Render(refusal.Descriptor, [.. refusal.Args]), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("engine", "StackElement", "A stack buffer element cannot be of the owned type 'Engine':")]
    public void AnElementRefusalNamesItsPositionOrDisciplineAndTheElementType(string element, string written, string expected)
    {
        var refusal = OwnedTypeArguments.Element(s.Of(element), Enum.Parse<ElementPosition>(written), s.Clones);

        Assert.NotNull(refusal);
        Assert.StartsWith(expected, DiagnosticRenderer.Render(refusal.Descriptor, [.. refusal.Args]), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("list", "engine")]
    [InlineData("shelf", "list")]
    public void AValueClosingASlotIsNotJudgedAsATypeArgument(string slot, string type)
    {
        var parameter = slot == "list" ? s.ListParameter : s.ShelfParameter;
        var written = s.Of(type);

        Assert.NotNull(Slot(parameter, written));
        Assert.Null(Slot(parameter, new LiftedType(written, 3L)));
    }

    [Theory]
    [InlineData("int", null, null)]
    [InlineData("unconstrained-parameter", "MIST0537", null)]
    [InlineData("owned-parameter", "MIST0536", "MIST0536")]
    public void AnUnconstrainedParameterInsideAnArgumentIsRefusedOnlyWhereItIsClosed(string inner, string? atItsOwnSlot, string? expected)
    {
        var pouch = new ClassType("Pouch<>", "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>())
        {
            Modifiers = DeclarationFragments.Public with { IsOwned = true, IsReadonly = true },
        };
        var held = new TypeParameter("T", 0, new Scope(null), pouch);
        pouch.TypeParametersList.Add(held);
        pouch.FieldsList.Add(new Field("Item", held, OwnershipKind.Unrestricted, DeclarationFragments.Public with { IsReadonly = true }) { DeclaringType = pouch });
        var argument = s.Of(inner);

        Assert.Equal(atItsOwnSlot, Slot(held, argument)?.Descriptor.Number.Value);
        Assert.Equal(expected, Slot(s.ListParameter, new ConstructedType(pouch, [argument]))?.Descriptor.Number.Value);
    }

    private TypeArgumentRefusal? Slot(TypeParameter parameter, IMistType argument)
    {
        return OwnedTypeArguments.Slot(new TypeArgumentClosing(parameter, argument, HandBuiltModel.Node(), TypeSubstitution.Empty), argument, s.Clones);
    }

    private static TypeParameter Constrained(SubstructuralDiscipline discipline)
    {
        var parameter = new TypeParameter("T", 0, new Scope(null), null);
        TypeParameterConstraintKind? kind = discipline switch
        {
            SubstructuralDiscipline.Linear => TypeParameterConstraintKind.Linear,
            SubstructuralDiscipline.Affine => TypeParameterConstraintKind.Affine,
            SubstructuralDiscipline.Relevant => TypeParameterConstraintKind.Relevant,
            _ => null,
        };

        if(kind is { } constraint)
        {
            parameter.ConstraintsList.Add(new KeywordConstraint(constraint));
        }

        return parameter;
    }

    [Theory]
    [InlineData("token", "string", null)]
    [InlineData("int", "string", null)]
    [InlineData("token", "list", "MIST0537")]
    [InlineData("int", "list", null)]
    public void AnAliasOverTheOrdinaryProjectionIsJudgedByTheProjectionItsUseSelects(string argument, string error, string? expected)
    {
        var result = new ClassType("Result<,>", "Standard", new Scope(null), null, null) { Modifiers = DeclarationFragments.Public with { IsOwned = true } };
        var slot = new TypeParameter("T", 0, result.Scope, result) { ProjectedOwnership = OwnershipKind.Owned };
        slot.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Owned));
        result.TypeParametersList.Add(slot);
        result.TypeParametersList.Add(new TypeParameter("E", 1, result.Scope, result));
        var ordinary = new ClassType("ResultʹOwnedʹUnrestricted<,>", "Standard", result.Scope, null, null)
        { ProjectionSource = result, ProjectionMode = OwnershipKind.Unrestricted, IsUndisciplinedProjection = true };
        ordinary.TypeParametersList.Add(new TypeParameter("T", 0, ordinary.Scope, ordinary) { ProjectedOwnership = OwnershipKind.Unrestricted });
        ordinary.TypeParametersList.Add(new TypeParameter("E", 1, ordinary.Scope, ordinary));
        result.UndisciplinedProjections.Add(OwnershipKind.Unrestricted, ordinary);
        var alias = new TypeAlias("Result", "Standard", new Scope(null), null, DeclarationFragments.At<TypeAliasDeclarationNode>()) { Modifiers = DeclarationFragments.Public };
        var placeholder = new TypeParameter("T", 0, alias.Scope, alias);
        alias.TypeParametersList.Add(placeholder);
        alias.AliasedType = new ConstructedType(ordinary, [placeholder, s.Of(error)]);

        Assert.Equal(expected, OwnedTypeArguments.Expansion(alias, Closing(alias, s.Of(argument)), s.Clones).SingleOrDefault()?.Descriptor.Number.Value);
    }

    private static TypeArgumentClosing Closing(IHasTypeParameters definition, IMistType argument)
    {
        return new TypeArgumentClosing(
            definition.TypeParametersList[0], argument, HandBuiltModel.Node(), TypeSubstitution.ForParameters(definition.TypeParametersList, [argument]));
    }
}