using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis;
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
    [InlineData("engine", "ArrayElement", "MIST0538")]
    [InlineData("optional-engine", "ArrayElement", "MIST0538")]
    [InlineData("owned-parameter", "ArrayElement", "MIST0538")]
    [InlineData("token", "ArrayElement", "MIST0458")]
    [InlineData("optional-token", "ArrayElement", "MIST0458")]
    [InlineData("linear-parameter", "ArrayElement", "MIST0458")]
    [InlineData("token", "StackElement", "MIST0538")]
    [InlineData("engine", "FunctionParameter", "MIST0538")]
    [InlineData("engine", "FunctionResult", "MIST0538")]
    [InlineData("int", "FunctionResult", null)]
    [InlineData("alias-placeholder", "ArrayElement", null)]
    public void AnOrdinaryContainerRefusesAnOwnedValueElement(string element, string written, string? expected)
    {
        var position = Enum.Parse<ElementPosition>(written);
        Assert.Equal(expected, OwnedTypeArguments.Element(s.Of(element), position, s.Clones)?.Descriptor.Number.Value);
    }

    [Theory]
    [InlineData("bag", "engine", "MIST0536")]
    [InlineData("bag", "int", null)]
    [InlineData("optional", "engine", null)]
    [InlineData("pending", "engine", null)]
    [InlineData("pending", "list", "MIST0537")]
    [InlineData("array", "engine", "MIST0538")]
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
    [InlineData("holder-of-array", "engine", "MIST0538")]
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
    [InlineData("engine-array", true)]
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

    private TypeArgumentRefusal? Slot(TypeParameter parameter, IMistType argument)
    {
        return OwnedTypeArguments.Slot(new TypeArgumentClosing(parameter, argument, HandBuiltModel.Node(), TypeSubstitution.Empty), argument, s.Clones);
    }

    private static TypeArgumentClosing Closing(IHasTypeParameters definition, IMistType argument)
    {
        return new TypeArgumentClosing(
            definition.TypeParametersList[0], argument, HandBuiltModel.Node(), TypeSubstitution.ForParameters(definition.TypeParametersList, [argument]));
    }
}

[Trait("Tier", "1")]
public sealed class OwnedConstraintDecisionTests
{
    private readonly OwnedTypeArgumentShapes s = new();

    [Theory]
    [InlineData("engine")]
    [InlineData("unmodified-subclass")]
    [InlineData("optional-engine")]
    [InlineData("int")]
    [InlineData("newtype-of-engine")]
    public void TheOwnedConstraintAdmitsAnOwnedTypeWithNoSubstructuralDiscipline(string argument)
    {
        Assert.Null(Decide(TypeParameterConstraintKind.Owned, s.Of(argument)));
    }

    [Theory]
    [InlineData("token")]
    [InlineData("affine")]
    [InlineData("optional-token")]
    [InlineData("ordinary-class")]
    [InlineData("optional-int")]
    [InlineData("function")]
    [InlineData("engine-or-relevant")]
    [InlineData("engine-or-optional-relevant")]
    [InlineData("engine-and-relevant")]
    public void TheOwnedConstraintRefusesAnOrdinaryOrSubstructuralArgument(string argument)
    {
        Assert.Equal("MIST0178", Decide(TypeParameterConstraintKind.Owned, s.Of(argument))?.Number.Value);
    }

    [Theory]
    [InlineData("engine-and-list")]
    [InlineData("optional-engine-or-list")]
    public void AnOwnedCompositeSatisfiesTheConstraintAndLeavesItsOtherMembersToWhereItIsWritten(string argument)
    {
        Assert.Null(Decide(TypeParameterConstraintKind.Owned, s.Of(argument)));
    }

    [Theory]
    [InlineData(TypeParameterConstraintKind.Linear, "token", true)]
    [InlineData(TypeParameterConstraintKind.Linear, "optional-token", true)]
    [InlineData(TypeParameterConstraintKind.Affine, "affine", true)]
    [InlineData(TypeParameterConstraintKind.Affine, "token", true)]
    [InlineData(TypeParameterConstraintKind.Linear, "affine", false)]
    [InlineData(TypeParameterConstraintKind.Linear, "engine", false)]
    [InlineData(TypeParameterConstraintKind.Linear, "int-and-list", false)]
    [InlineData(TypeParameterConstraintKind.Linear, "function", false)]
    [InlineData(TypeParameterConstraintKind.Affine, "optional-engine", false)]
    public void ALinearOrAffineConstraintNeedsAnOwnedHoldableArgumentOfThatDiscipline(TypeParameterConstraintKind kind, string argument, bool satisfied)
    {
        Assert.Equal(satisfied, Decide(kind, s.Of(argument)) is null);
    }

    [Theory]
    [InlineData(TypeParameterConstraintKind.Linear, "int-and-token")]
    [InlineData(TypeParameterConstraintKind.Affine, "int-and-token")]
    [InlineData(TypeParameterConstraintKind.Linear, "optional-int-and-token")]
    [InlineData(TypeParameterConstraintKind.Relevant, "int-and-relevant")]
    public void ASubstructuralConstraintRefusesATupleWhoseMembersCarryADiscipline(TypeParameterConstraintKind kind, string argument)
    {
        Assert.Equal("MIST0178", Decide(kind, s.Of(argument))?.Number.Value);
    }

    private MistDiagnostic? Decide(TypeParameterConstraintKind kind, IMistType argument)
    {
        var closing = new TypeArgumentClosing(s.BoxParameter, argument, HandBuiltModel.Node(), TypeSubstitution.Empty);
        return ConstraintAnalyzer.Decide(closing, new KeywordConstraint(kind), s.Interner, s.Clones);
    }
}

[Trait("Tier", "1")]
public sealed class OwnedTypeHoldingTests
{
    private readonly OwnedTypeArgumentShapes s = new();

    [Theory]
    [InlineData("token", SubstructuralDiscipline.Linear)]
    [InlineData("optional-token", SubstructuralDiscipline.Linear)]
    [InlineData("affine", SubstructuralDiscipline.Affine)]
    [InlineData("affine-or-relevant", SubstructuralDiscipline.Linear)]
    [InlineData("linear-parameter", SubstructuralDiscipline.Linear)]
    [InlineData("relevant-class", SubstructuralDiscipline.Relevant)]
    [InlineData("engine", SubstructuralDiscipline.None)]
    [InlineData("int", SubstructuralDiscipline.None)]
    public void ADisciplineIsTheJoinOfWhatTheTypeHolds(string shape, SubstructuralDiscipline expected)
    {
        Assert.Equal(expected, OwnedTypes.DisciplineOf(s.Of(shape)));
    }
}

internal sealed class OwnedTypeArgumentShapes
{
    private readonly HandBuiltModel built = new();

    public OwnedTypeArgumentShapes()
    {
        Int32 = Intrinsic(new StructType("Int32", "Standard", new Scope(null), null, null), owned: true, readOnly: true);
        Text = Intrinsic(new ClassType("String", "Standard", new Scope(null), null, null), owned: true, readOnly: true);
        Void = new StructType("Void", "Standard", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>()) { Modifiers = DeclarationFragments.Public };
        List = new ClassType("List<>", "System.Collections.Generic", new Scope(null), null, null) { Modifiers = DeclarationFragments.Public };
        ListParameter = Parameter(List, "T");
        Engine = Class("Engine", new MemberModifiers { IsOwned = true });
        Hold(Engine, "Rpm", Int32);
        Token = Class("Token", new MemberModifiers { Discipline = SubstructuralDiscipline.Linear });
        Hold(Token, "Id", Int32);
        Counter = Class("Counter", default);
        Hold(Counter, "Count", Int32);
        var box = Class("Box<>", new MemberModifiers { IsOwned = true });
        BoxParameter = Parameter(box, "T", TypeParameterConstraintKind.Owned);
        DeskParameter = Parameter(Class("Desk<>", new MemberModifiers { Discipline = SubstructuralDiscipline.Linear }), "T", TypeParameterConstraintKind.Linear);
        Shelf = Class("Shelf<>", new MemberModifiers { IsOwned = true });
        ShelfParameter = Parameter(Shelf, "T");
        var holder = Class("Holder<>", new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant });
        RelevantParameter = Parameter(holder, "T", TypeParameterConstraintKind.Relevant);
        var valueTask = Intrinsic(new ClassType("ValueTask<>", "Standard", new Scope(null), null, null), owned: false, readOnly: false);
        valueTask.Modifiers = valueTask.Modifiers with { Discipline = SubstructuralDiscipline.Linear };
        ValueTaskParameter = Parameter(valueTask, "TResult");
        var foo = new AbstractType("IFoo<>", "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>()) { Modifiers = DeclarationFragments.Public };
        FooParameter = Parameter(foo, "T");
        BaseParameter = Parameter(Class("Base<>", default), "T");
        Array = Intrinsic(new ClassType("Array<,>", "Standard", new Scope(null), null, null), owned: false, readOnly: false);
        _ = Parameter(Array, "T");
        Clones = new CloneDerivation([Engine, Token, Counter, Shelf]);
    }

    public CloneDerivation Clones { get; }

    public TypeInterner Interner => built.Interner;

    public StructType Int32 { get; }

    public ClassType Text { get; }

    public StructType Void { get; }

    public ClassType List { get; }

    public TypeParameter ListParameter { get; }

    public ClassType Engine { get; }

    public ClassType Token { get; }

    public ClassType Counter { get; }

    public ClassType Shelf { get; }

    public TypeParameter BoxParameter { get; }

    public TypeParameter ShelfParameter { get; }

    public TypeParameter DeskParameter { get; }

    public TypeParameter RelevantParameter { get; }

    public TypeParameter ValueTaskParameter { get; }

    public TypeParameter FooParameter { get; }

    public TypeParameter BaseParameter { get; }

    public ClassType Array { get; }

    public IMistType ListOf(IMistType element)
    {
        return new ConstructedType(List, [element]);
    }

    public IMistType ArrayOf(IMistType element)
    {
        return new ConstructedType(Array, [element, new LiftedType(Int32, 3L)]);
    }

    public IMistType Of(string shape)
    {
        return shape switch
        {
            "int" => Int32,
            "string" => Text,
            "void" => Void,
            "engine" => Engine,
            "token" => Token,
            "affine" => Holding(Class("Lease", new MemberModifiers { Discipline = SubstructuralDiscipline.Affine })),
            "affine-or-relevant" => new UnionType([Holding(Class("Lease", new MemberModifiers { Discipline = SubstructuralDiscipline.Affine })), Of("relevant-class")]),
            "ordinary-class" => Counter,
            "relevant-class" => Class("Guard", new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant }),
            "ref-struct" => new StructType("Cursor", "Probe", new Scope(null), null, null) { Modifiers = DeclarationFragments.Public with { IsRef = true } },
            "unmodified-subclass" => Class("Turbo", default, Engine),
            "optional-int" => new UnionType([Int32, Void]),
            "optional-engine" => new UnionType([Engine, Void]),
            "optional-token" => new UnionType([Token, Void]),
            "optional-list" => new UnionType([ListOf(Int32), Void]),
            "engine-tuple" => new TupleType([Int32, Engine]),
            "engine-and-list" => new TupleType([Engine, ListOf(Int32)]),
            "int-and-list" => new TupleType([Int32, ListOf(Int32)]),
            "optional-engine-or-list" => new UnionType([Engine, ListOf(Int32)]),
            "list" => ListOf(Int32),
            "function" => new FunctionType([Int32], Int32),
            "newtype-of-engine" => new Newtype("Motor", "Probe", new Scope(null), null, DeclarationFragments.At<NewtypeDeclarationNode>()) { SourceType = Engine },
            "unconstrained-parameter" => Parameter(GenericMethod(), "U"),
            "owned-parameter" => Parameter(GenericMethod(), "U", TypeParameterConstraintKind.Owned),
            "linear-parameter" => Parameter(GenericMethod(), "U", TypeParameterConstraintKind.Linear),
            "relevant-parameter" => Parameter(GenericMethod(), "U", TypeParameterConstraintKind.Relevant),
            "shelf-parameter" => ShelfParameter,
            "box-parameter" => BoxParameter,
            "desk-parameter" => DeskParameter,
            "newtype-placeholder" => Newtype("list").TypeParametersList[0],
            "unknown" => UnknownType.Instance,
            "engine-or-relevant" => new UnionType([Engine, Of("relevant-class")]),
            "engine-or-optional-relevant" => new UnionType([Engine, Of("relevant-class"), Void]),
            "engine-and-relevant" => new TupleType([Engine, Of("relevant-class")]),
            "int-and-token" => new TupleType([Int32, Token]),
            "int-and-relevant" => new TupleType([Int32, Of("relevant-class")]),
            "optional-int-and-token" => new UnionType([new TupleType([Int32, Token]), Void]),
            "alias-placeholder" => Alias("bag").TypeParametersList[0],
            "error" => ErrorType.Instance,
            "array" => ArrayOf(Int32),
            "spread-of-engine" => new SpreadType(Engine),
            "spread-of-list" => new SpreadType(ListOf(Int32)),
            "optional-pending" => new UnionType([new ConstructedType(ValueTaskParameter.DeclaringType!, [ShelfParameter]), Void]),
            _ => throw new ArgumentOutOfRangeException(nameof(shape)),
        };
    }

    public TypeAlias Alias(string shape)
    {
        var alias = new TypeAlias(shape, "Probe", new Scope(null), null, DeclarationFragments.At<TypeAliasDeclarationNode>()) { Modifiers = DeclarationFragments.Public };
        var placeholder = Parameter(alias, "T");
        alias.AliasedType = shape switch
        {
            "bag" => ListOf(placeholder),
            "bag-of-engine" => new UnionType([ListOf(Engine), placeholder]),
            "optional" => new UnionType([placeholder, Void]),
            "pending" => new ConstructedType(ValueTaskParameter.DeclaringType!, [new UnionType([placeholder, Void])]),
            "array" => ArrayOf(placeholder),
            "action" => new FunctionType([placeholder], Void),
            "clonable" => new ConstructedType(FooParameter.DeclaringType!, [placeholder]),
            _ => throw new ArgumentOutOfRangeException(nameof(shape)),
        };

        return alias;
    }

    public IHasTypeParameters Newtype(string shape)
    {
        var newtype = new Newtype(shape, "Probe", new Scope(null), null, DeclarationFragments.At<NewtypeDeclarationNode>()) { Modifiers = DeclarationFragments.Public };
        var placeholder = Parameter(newtype, "T");
        if(shape == "list")
        {
            newtype.SourceType = ListOf(placeholder);
            return newtype;
        }

        var holder = (ClassType)BaseParameter.DeclaringType!;
        var clone = Class(shape, DeclarationFragments.Public);
        clone.TypeParametersList.Add(placeholder);
        (clone.CloneSource, clone.CloneSourceType) = shape switch
        {
            "holder" => (holder, new ConstructedType(holder, [placeholder])),
            "shelf" => (Shelf, new ConstructedType(Shelf, [placeholder])),
            "holder-of-array" => (holder, (IMistType)new ConstructedType(holder, [ArrayOf(placeholder)])),
            _ => throw new ArgumentOutOfRangeException(nameof(shape)),
        };

        return clone;
    }

    private static Method GenericMethod()
    {
        var host = new ClassType("Host", "Probe", new Scope(null), null, null) { Modifiers = DeclarationFragments.Public };
        return DeclarationFragments.Method(host, "Make", host);
    }

    private static TypeParameter Parameter(IHasTypeParameters owner, string name, TypeParameterConstraintKind? constraint = null)
    {
        var parameter = new TypeParameter(name, owner.TypeParametersList.Count, new Scope(null), owner as MistType)
        {
            DeclaringMethod = owner as Method,
        };
        owner.TypeParametersList.Add(parameter);

        if(constraint is { } kind)
        {
            parameter.ConstraintsList.Add(new KeywordConstraint(kind));
        }

        return parameter;
    }

    private static T Intrinsic<T>(T type, bool owned, bool readOnly) where T : ConcreteType
    {
        type.Modifiers = DeclarationFragments.Public with { IsIntrinsic = true, IsOwned = owned, IsReadonly = readOnly };
        return type;
    }

    private static ClassType Class(string name, MemberModifiers modifiers, MistType? baseType = null)
    {
        return new ClassType(name, "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>())
        {
            Modifiers = modifiers with { Accessibility = Accessibility.Public },
            BaseType = baseType,
        };
    }

    private ClassType Holding(ClassType type)
    {
        Hold(type, "Id", Int32);
        return type;
    }

    private static void Hold(ConcreteType holder, string name, IMistType type)
    {
        holder.FieldsList.Add(new Field(name, type, OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = holder });
    }
}