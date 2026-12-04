using Mist.Generated;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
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

    [Theory]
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
    public void AnOwnedConstrainedParameterIsTheOwnedValueThatMakesTheCompositeOwned()
    {
        var t = Parameter(TypeParameterConstraintKind.Owned);

        var refusal = OwnedFieldTypes.CompositeRefusal(CompositeKind.Tuple, [t, stringBuilder], Clones);

        Assert.NotNull(refusal);
        Assert.Same(t, refusal.Owned);
        Assert.Same(stringBuilder, refusal.Member);
    }

    [Theory]
    [InlineData("void")]
    [InlineData("int")]
    [InlineData("owned")]
    public void AnOwnedValueBesideAnOwnedOrUnchangeableMemberIsAdmitted(string shape)
    {
        Assert.Null(OwnedFieldTypes.CompositeRefusal(CompositeKind.Union, [engine, Other(shape)], Clones));
    }

    [Fact]
    public void ACompositeWithNoOwnedValueIsOrdinaryAndNotThisRulesToJudge()
    {
        Assert.Null(OwnedFieldTypes.CompositeRefusal(CompositeKind.Tuple, [int32, stringBuilder], Clones));
    }

    [Theory]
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
        var origin = HandBuiltModel.Node(10);
        var closing = new TypeClosing(alias, [parameter], null, origin, inBody ? new BodyScope(method.Scope) : method.Scope);
        var at = HandBuiltModel.Node(30);
        var interner = new TypeInterner();
        var argument = owned ? (IMistType)engine : int32;
        var call = new MemberClosing(method.Scope, TypeSubstitution.ForMethod(method, [argument]), at);

        var refusals = OwnedFieldTypes.ClosedCompositeRefusals(
            [new ScopedTypeUse(closing.Resolve(interner)!, origin, closing.BoundIn)], [call], interner, Clones);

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
    [InlineData(false)]
    [InlineData(true)]
    public void AMethodClosingJudgesTheTupleInferredFromItsTypeParameter(bool owned)
    {
        var program = HandBuiltModel.Class("Program");
        var method = DeclarationFragments.Method(program, "Inspect", nothing);
        var parameter = DeclarationFragments.Parameter(method, method.Scope, "T");
        var use = new ScopedTypeUse(new TupleType([parameter, stringBuilder]), HandBuiltModel.Node(20), new BodyScope(method.Scope));
        var at = HandBuiltModel.Node(30);
        var call = new MemberClosing(method.Scope, TypeSubstitution.ForMethod(method, [owned ? engine : int32]), at);

        var refusals = OwnedFieldTypes.ClosedCompositeRefusals([use], [call], new TypeInterner(), Clones);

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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void APartialClosingWaitsForAnOpenMemberAndStillJudgesAChangedComposite(bool hasOrdinaryMember)
    {
        var program = HandBuiltModel.Class("Program");
        var method = DeclarationFragments.Method(program, "Inspect", nothing);
        var first = DeclarationFragments.Parameter(method, method.Scope, "T");
        var second = DeclarationFragments.Parameter(method, method.Scope, "U");
        var type = new UnionType(hasOrdinaryMember ? [first, second, stringBuilder] : [first, second]);
        var at = HandBuiltModel.Node(30);
        var call = new MemberClosing(method.Scope, TypeSubstitution.ForMethod(method, [engine]), at);

        var refusals = OwnedFieldTypes.ClosedCompositeRefusals(
            [new ScopedTypeUse(type, HandBuiltModel.Node(), method.Scope)], [call], new TypeInterner(), Clones);

        if(!hasOrdinaryMember)
        {
            Assert.Empty(refusals);
            return;
        }

        var (node, refusal) = Assert.Single(refusals);
        Assert.Same(at, node);
        Assert.Same(stringBuilder, refusal.Member);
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