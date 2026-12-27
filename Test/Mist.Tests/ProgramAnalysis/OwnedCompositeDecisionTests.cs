using Mist.Generated;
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

public sealed class OwnedCompositeDecisionTests
{
    private static readonly CloneDerivation Clones = new([]);

    private readonly StructType int32 = new("Int32", "Standard", new Scope(null), null, null)
    {
        Modifiers = DeclarationFragments.Public with { IsIntrinsic = true, IsOwned = true, IsReadonly = true },
    };
    private readonly ClassType stringBuilder = new("StringBuilder", "System.Text", new Scope(null), null, null);
    private readonly StructType nothing = new("Void", "Standard", new Scope(null), null, null);
    private readonly ClassType engine = Owned("Engine");

    [Fact]
    [Trait("Tier", "1")]
    public void AQualifiedLoanInAnOwnedUnionKeepsItsSeparateRelease()
    {
        var loan = QualifiedType.Create(engine, OwnershipKind.Borrowed);
        Assert.Null(OwnedFieldTypes.CompositeRefusal(CompositeKind.Union, [Owned("Receipt"), loan, int32], Clones));
        Assert.NotNull(OwnedFieldTypes.CompositeRefusal(CompositeKind.Tuple, [Owned("Receipt"), loan], Clones));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("ordinary-class", "StringBuilder")]
    [InlineData("array", "int[3]")]
    [InlineData("unconstrained-parameter", "T")]
    public void AnOwnedValueBesideAMemberThatNeedNotBeOwnedIsRefused(string shape, string member)
    {
        var refusal = OwnedFieldTypes.CompositeRefusal(CompositeKind.Union, [engine, Other(shape)], Clones);

        Assert.NotNull(refusal);
        Assert.Same(engine, refusal.Owned);
        Assert.Equal(member, TypeDisplay.Mist(refusal.Member));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AnOwnedConstrainedParameterIsTheOwnedValueThatMakesTheCompositeOwned()
    {
        var t = Parameter(TypeParameterConstraintKind.Owned);

        var refusal = OwnedFieldTypes.CompositeRefusal(CompositeKind.Tuple, [t, stringBuilder], Clones);

        Assert.NotNull(refusal);
        Assert.Same(t, refusal.Owned);
        Assert.Same(stringBuilder, refusal.Member);
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("void")]
    [InlineData("int")]
    [InlineData("owned")]
    public void AnOwnedValueBesideAnOwnedOrUnchangeableMemberIsAdmitted(string shape)
    {
        Assert.Null(OwnedFieldTypes.CompositeRefusal(CompositeKind.Union, [engine, Other(shape)], Clones));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void ACompositeWithNoOwnedValueIsOrdinaryAndNotThisRulesToJudge()
    {
        Assert.Null(OwnedFieldTypes.CompositeRefusal(CompositeKind.Tuple, [int32, stringBuilder], Clones));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(false)]
    [InlineData(true)]
    public void ANestedCompositeIsJudgedWhereverTheOwnedValueSits(bool innerHoldsTheOwnedValue)
    {
        var inner = new TupleType(innerHoldsTheOwnedValue ? [engine, stringBuilder] : [int32, stringBuilder]);

        var refusal = OwnedFieldTypes.CompositeRefusal(new TupleType([engine, inner]), Clones);

        Assert.NotNull(refusal);
        Assert.Same(stringBuilder, refusal.Member);
        Assert.Equal(CompositeKind.Tuple, refusal.Kind);
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public void AClosedTypeArgumentIsJudgedAsACompleteComposite(bool union, bool admitted)
    {
        IMistType other = admitted ? int32 : stringBuilder;
        IMistType composite = union ? new UnionType([engine, other]) : new TupleType([engine, other]);
        var definition = Owned("Wrapper<>");
        _ = DeclarationFragments.Parameter(definition, definition.Scope, "Value");
        var wrapper = new ConstructedType(definition, [composite]);

        var refusal = OwnedFieldTypes.CompositeRefusal(wrapper, Clones);

        if(admitted)
        {
            Assert.Null(refusal);
            return;
        }

        Assert.NotNull(refusal);
        Assert.Equal(union ? CompositeKind.Union : CompositeKind.Tuple, refusal.Kind);
        Assert.Same(engine, refusal.Owned);
        Assert.Same(stringBuilder, refusal.Member);
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(true)]
    [InlineData(false)]
    public void AnAliasWithNoParametersOfItsOwnIsJudgedWithItsEnclosingArguments(bool ownedArgument)
    {
        var outer = Owned("Outer<>");
        var parameter = DeclarationFragments.Parameter(outer, outer.Scope, "T");
        var alias = new TypeAlias("Choice", "Probe", new Scope(outer.Scope), outer, DeclarationFragments.At<TypeAliasDeclarationNode>())
        {
            AliasedType = new UnionType([parameter, stringBuilder]),
        };
        var enclosing = new ConstructedType(outer, [ownedArgument ? engine : int32]);
        var closing = new TypeClosing(alias, [], enclosing, HandBuiltModel.Node(), BoundIn: null);

        var refusal = OwnedFieldTypes.CompositeRefusal(closing, Clones, interner: null);

        if(!ownedArgument)
        {
            Assert.Null(refusal);
            return;
        }

        Assert.NotNull(refusal);
        Assert.Equal(CompositeKind.Union, refusal.Kind);
        Assert.Same(engine, refusal.Owned);
        Assert.Same(stringBuilder, refusal.Member);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void ClosingAMethodJudgesTheCompositeInItsSignatureOrBody(bool inBody, bool owned)
    {
        var program = HandBuiltModel.Class("Program");
        var method = DeclarationFragments.Method(program, "Inspect", nothing);
        var parameter = DeclarationFragments.Parameter(method, method.Scope, "T");
        var alias = new TypeAlias("Choice<>", "Probe", program.Scope, null, BindingFragments.At<TypeAliasDeclarationNode>());
        var slot = DeclarationFragments.Parameter(alias, alias.Scope, "Choice");
        alias.AliasedType = new UnionType([slot, stringBuilder, nothing]);
        var at = HandBuiltModel.Node(30);
        var interner = new TypeInterner();
        var argument = owned ? (IMistType)engine : int32;
        var call = new MemberClosing(method.Scope, TypeSubstitution.ForMethod(method, [argument]), at);
        var choice = interner.GetOrCreateConstructedType(alias, [parameter]);
        if(!inBody)
        {
            method.ParametersList.Add(new Parameter("choice", choice));
        }

        var refusals = Refusals(inBody ? [new TypeUse(choice, HandBuiltModel.Node(10), new BodyScope(method.Scope))] : [], [call], interner, Clones);

        if(!owned)
        {
            Assert.Empty(refusals);
            return;
        }

        var (node, refusal) = Assert.Single(refusals);
        Assert.Same(at, node);
        Assert.Same(engine, refusal.Owned);
        Assert.Same(stringBuilder, refusal.Member);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false)]
    [InlineData(true)]
    public void AMethodClosingJudgesTheTupleInferredFromItsTypeParameter(bool owned)
    {
        var program = HandBuiltModel.Class("Program");
        var method = DeclarationFragments.Method(program, "Inspect", nothing);
        var parameter = DeclarationFragments.Parameter(method, method.Scope, "T");
        var use = new TypeUse(new TupleType([parameter, stringBuilder]), HandBuiltModel.Node(20), new BodyScope(method.Scope));
        var at = HandBuiltModel.Node(30);
        var call = new MemberClosing(method.Scope, TypeSubstitution.ForMethod(method, [owned ? engine : int32]), at);

        var refusals = Refusals([use], [call], new TypeInterner(), Clones);

        if(!owned)
        {
            Assert.Empty(refusals);
            return;
        }

        var (node, refusal) = Assert.Single(refusals);
        Assert.Same(at, node);
        Assert.Equal(CompositeKind.Tuple, refusal.Kind);
        Assert.Same(engine, refusal.Owned);
        Assert.Same(stringBuilder, refusal.Member);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void APartialClosingDefersTheCompositeUntilItsLastArgumentCloses()
    {
        var program = HandBuiltModel.Class("Program");
        var method = DeclarationFragments.Method(program, "Inspect", nothing);
        var first = DeclarationFragments.Parameter(method, method.Scope, "T");
        var second = DeclarationFragments.Parameter(method, method.Scope, "U");
        var type = new UnionType([first, second, stringBuilder]);
        var partial = new MemberClosing(method.Scope, TypeSubstitution.ForMethod(method, [engine]), HandBuiltModel.Node(10));
        var at = HandBuiltModel.Node(30);
        var closed = new MemberClosing(method.Scope, TypeSubstitution.ForMethod(method, [engine, nothing]), at);
        var use = new TypeUse(type, HandBuiltModel.Node(20), method.Scope);

        var (node, refusal) = Assert.Single(Refusals([use], [partial, closed], new TypeInterner(), Clones));

        Assert.Same(at, node);
        Assert.Same(stringBuilder, refusal.Member);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(true)]
    [InlineData(false)]
    public void ACompositeItsDeclarationAlreadyRefusesIsNotRefusedAgainAtAClosing(bool constrained)
    {
        var program = HandBuiltModel.Class("Program");
        var method = DeclarationFragments.Method(program, "Inspect", nothing);
        var parameter = DeclarationFragments.Parameter(method, method.Scope, "T");
        if(constrained)
        {
            parameter.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Owned));
        }

        var interner = new TypeInterner();
        var written = interner.GetOrCreateUnionType([parameter, stringBuilder]);
        var use = new TypeUse(written, HandBuiltModel.Node(20), new BodyScope(method.Scope));
        var at = HandBuiltModel.Node(30);
        var call = new MemberClosing(method.Scope, TypeSubstitution.ForMethod(method, [engine]), at);

        var refusals = Refusals([use], [call], interner, Clones, [written]);

        if(constrained)
        {
            Assert.Empty(refusals);
            return;
        }

        var (node, refusal) = Assert.Single(refusals);
        Assert.Same(at, node);
        Assert.Same(engine, refusal.Owned);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ACompositeReachedByAnAdapterAndThenByAPlainClosingIsRefusedOnce()
    {
        var program = HandBuiltModel.Class("Program");
        var method = DeclarationFragments.Method(program, "Adapt", nothing);
        var parameter = DeclarationFragments.Parameter(method, method.Scope, "T");
        var use = new TypeUse(new TupleType([parameter, stringBuilder]), HandBuiltModel.Node(5), new BodyScope(method.Scope));
        var closing = TypeSubstitution.ForMethod(method, [engine]);
        var adapted = HandBuiltModel.Node(10);
        MemberClosing[] calls =
        [
            new(method.Scope, closing, adapted, HasAdaptedStorage: true),
            new(method.Scope, closing, HandBuiltModel.Node(20)),
        ];

        var (node, refusal) = Assert.Single(Refusals([use], calls, new TypeInterner(), Clones));

        Assert.Same(adapted, node);
        Assert.Same(stringBuilder, refusal.Member);
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(false)]
    [InlineData(true)]
    public void AClosedCompositeWhoseOpenFormIsRefusedWhereWrittenIsNotRefusedThroughAnotherRoute(bool parameterFirst)
    {
        var holder = Owned("Holder");
        var parameter = DeclarationFragments.Parameter(holder, holder.Scope, "T");
        var interner = new TypeInterner();
        var written = interner.GetOrCreateTupleType([engine, parameter]);
        var closed = interner.GetOrCreateTupleType([engine, stringBuilder]);
        ClosedTypeUse[] uses =
        [
            new(closed, HandBuiltModel.Node(10), null, "", Open: written, HoldsStorage: true),
            new(closed, HandBuiltModel.Node(20), null, "", Open: parameter, HoldsStorage: true),
        ];

        Assert.Empty(OwnedFieldTypes.ClosedCompositeRefusals(parameterFirst ? uses.Reverse() : uses, Clones, [written]));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ACompositeRefusedWhereWrittenIsNotRefusedAgainThroughAGenericContainersField()
    {
        var box = Owned("Box<>");
        var item = DeclarationFragments.Parameter(box, box.Scope, "X");
        item.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Owned));
        box.FieldsList.Add(new Field("Item", item, OwnershipKind.Unrestricted, default) { DeclaringType = box });
        var program = HandBuiltModel.Class("Program");
        var method = DeclarationFragments.Method(program, "Keep", nothing);
        var parameter = DeclarationFragments.Parameter(method, method.Scope, "T");
        parameter.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Owned));
        var interner = new TypeInterner();
        var written = interner.GetOrCreateTupleType([parameter, stringBuilder]);
        var use = new TypeUse(new ConstructedType(box, [written]), HandBuiltModel.Node(20), new BodyScope(method.Scope));
        var call = new MemberClosing(method.Scope, TypeSubstitution.ForMethod(method, [engine]), HandBuiltModel.Node(30));

        Assert.Empty(Refusals([use], [call], interner, Clones, [written]));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AUnionThatSubstitutionReordersKeepsEachMembersOwnFormBeforeSubstitution()
    {
        var list = new ClassType("List<>", "Standard", new Scope(null), null, null);
        _ = DeclarationFragments.Parameter(list, list.Scope, "E");
        var program = HandBuiltModel.Class("Program");
        var method = DeclarationFragments.Method(program, "Keep", nothing);
        var parameter = DeclarationFragments.Parameter(method, method.Scope, "T");
        var interner = new TypeInterner();
        var written = interner.GetOrCreateTupleType([parameter, stringBuilder]);
        var union = interner.GetOrCreateUnionType([new ConstructedType(list, [written]), parameter]);
        var use = new TypeUse(union, HandBuiltModel.Node(20), new BodyScope(method.Scope));
        var call = new CallableUse(new MemberClosing(method.Scope, TypeSubstitution.ForMethod(method, [engine]), HandBuiltModel.Node(30)));
        ClosingUse[] uses = [use, call];

        var reached = new DeclarationClosings(CloneDerivation.Empty, new ClosingDependencies(uses), interner).Reach(uses).ToList();

        Assert.Same(parameter, Assert.IsType<UnionType>(union).Constituents[1]);
        var closedUnion = Assert.IsType<UnionType>(Assert.Single(reached, closing => closing.Type is UnionType).Type);
        Assert.Same(engine, closedUnion.Constituents[0]);
        var tuple = Assert.Single(reached, closing => closing.Type is ITupleType);
        Assert.Same(written, tuple.Open);
    }

    private static IEnumerable<(Storm.Runtime.SyntaxNode Node, OwnedFieldTypes.CompositeMember Refusal)> Refusals(
        IReadOnlyList<TypeUse> types, IEnumerable<MemberClosing> calls, TypeInterner interner, CloneDerivation clones, IMistType[]? written = null)
    {
        var uses = types.Cast<ClosingUse>().Concat(calls.Select(call => new CallableUse(call))).ToList();
        return OwnedFieldTypes.ClosedCompositeRefusals(new DeclarationClosings(clones, new ClosingDependencies(uses), interner).Reach(uses), clones, written);
    }

    private IMistType Other(string shape)
    {
        return shape switch
        {
            "ordinary-class" => stringBuilder,
            "array" => new ConstructedType(
                new ClassType("Array<,>", "Standard", new Scope(null), null, null) { Modifiers = DeclarationFragments.Public with { IsIntrinsic = true } },
                [int32, new LiftedType(int32, 3L)]),
            "unconstrained-parameter" => Parameter(null),
            "void" => nothing,
            "int" => int32,
            _ => Owned("Gearbox"),
        };
    }

    private static TypeParameter Parameter(TypeParameterConstraintKind? kind)
    {
        var holder = Owned("Holder");
        var t = DeclarationFragments.Parameter(holder, holder.Scope, "T");
        if(kind is { } constraint)
        {
            t.ConstraintsList.Add(new KeywordConstraint(constraint));
        }

        return t;
    }

    private static ClassType Owned(string name)
    {
        return new ClassType(name, "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>())
        {
            Modifiers = DeclarationFragments.Public with { IsOwned = true },
        };
    }
}