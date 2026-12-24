using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

/// <summary>
/// A class and its base each declare an overload of one parameter list that differs in what it requires of a type
/// argument (method-overloading Requirements 4.1 and 5.3). The base's overload may be a default it takes from an abstract.
/// </summary>
[Trait("Tier", "2")]
public sealed class InheritedConditionSelectionTests
{
    private readonly DeclarationFragments fragment = new();
    private readonly ClassType root;
    private readonly ClassType leaf;
    private readonly AbstractType first;
    private readonly AbstractType second;

    public InheritedConditionSelectionTests()
    {
        root = fragment.Class("Root");
        leaf = fragment.Class("Leaf");
        leaf.BaseType = root;
        first = fragment.Abstract("IFirst");
        second = fragment.Abstract("ISecond");
    }

    [Fact]
    public void ACallSelectsTheOverloadWhoseConstraintTheArgumentMeets()
    {
        var (inherited, own) = (Take(root, first), Take(leaf, second));

        Assert.Same(inherited, Select(leaf, Meeting(first)).Selected);
        Assert.Same(own, Select(leaf, Meeting(second)).Selected);
    }

    [Fact]
    public void ACallBothOverloadsAdmitIsAmbiguousAndNamesTheirConstraints()
    {
        var (inherited, own) = (Take(root, first), Take(leaf, second));

        var choice = Select(leaf, Meeting(first, second));

        Assert.Null(choice.Selected);
        Assert.Equal([own, inherited], choice.Ambiguous);
        var diagnostics = new DiagnosticBag();
        OverloadFailure.Report(choice, [own, inherited], [], "method 'Take'", HandBuiltModel.Node(), diagnostics);
        Assert.Contains("(U) where U : Refusal.ISecond, (U) where U : Refusal.IFirst", Assert.Single(diagnostics.ToImmutableArray()).Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, false, true)]
    [InlineData(false, true, false)]
    [InlineData(true, true, false)]
    public void ACallTheOwnOverloadRefusesSelectsTheDefaultItsBaseTakes(bool meetsDefault, bool meetsOwn, bool expectsDefault)
    {
        var (inherited, own) = (Default(root), Take(leaf, second));
        AbstractType[] contracts = [.. meetsDefault ? new[] { first } : [], .. meetsOwn ? new[] { second } : []];

        Assert.Same(expectsDefault ? inherited : own, Select(leaf, Meeting(contracts)).Selected);
    }

    [Fact]
    public void ACallNeitherTheOwnOverloadNorTheDefaultAdmitsNamesBothConstraints()
    {
        var (inherited, own) = (Default(root), Take(leaf, second));

        var choice = Select(leaf, Meeting());

        Assert.Null(choice.Selected);
        var diagnostics = new DiagnosticBag();
        OverloadFailure.Report(choice, [own, inherited], [], "method 'Take'", HandBuiltModel.Node(), diagnostics);
        Assert.Contains("(U) where U : ISecond, (U) where U : IFirst", Assert.Single(diagnostics.ToImmutableArray()).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AnOverloadOfTheClassThatListsTheAbstractHidesTheDefaultItMustFill()
    {
        _ = Default(leaf);
        var own = Take(leaf, second);

        Assert.Same(own, Select(leaf, Meeting(first)).Selected);
    }

    [Fact]
    public void ACallThroughTheBaseKeepsItsOneOverloadForTheConstraintToRefuse()
    {
        var inherited = Take(root, first);
        _ = Take(leaf, second);

        Assert.Same(inherited, Select(root, Meeting(second)).Selected);
    }

    [Fact]
    public void AnOverloadThatRepeatsTheInheritedConstraintLeavesTheInheritedOne()
    {
        var inherited = Take(root, first);
        _ = Take(leaf, first);

        Assert.Same(inherited, Select(leaf, Meeting(first)).Selected);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AMethodGroupTakesTheOverloadItsTargetAdmits(bool own)
    {
        Method[] overloads = [Take(root, first), Take(leaf, second)];
        var argument = Meeting(own ? second : first);
        var found = Found(leaf);
        var group = new MethodGroupExpression(HandBuiltModel.Node(), HandBuiltModel.Literal(leaf), "Take", found.Methods, null) { Paths = found.Paths };

        var converted = MethodGroupConversion.Convert(group, new FunctionType([argument], fragment.Built.Type("String")), fragment.Built.Interner);

        Assert.Same(overloads[own ? 1 : 0], Assert.IsType<FunctionReferenceExpression>(converted).Method);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AConstraintRepeatsTheInheritedOneAsTheBaseClauseClosesIt(bool alike)
    {
        var (integer, text) = (fragment.Built.Type("Int32"), fragment.Built.Type("String"));
        var contract = fragment.Abstract("IEq");
        _ = DeclarationFragments.Parameter(contract, contract.Scope, "V");
        var item = DeclarationFragments.Parameter(root, root.Scope, "T");
        leaf.BaseType = new ConstructedType(root, [integer]);
        var inherited = Take(root, new ConstructedType(contract, [item]));
        var own = Take(leaf, new ConstructedType(contract, [alike ? integer : text]));

        Assert.Equal(alike, OverloadSignature.Repeats(own, inherited, TypeSubstitution.ForReceiver((ConstructedType)leaf.BaseType)));
    }

    private OverloadChoice<Method> Select(ClassType receiver, IMistType argument)
    {
        var group = Found(receiver);
        return OverloadResolution.Select(
            group.Methods, [HandBuiltModel.Literal(argument)], null, null, fragment.Built.Interner, paths: group.Paths, sourceReceiver: receiver);
    }

    private static MethodGroupResult Found(ClassType receiver)
    {
        return Assert.IsType<MethodGroupResult>(TypeMemberLookup.Find(receiver, LookupRequest.Member("Take", MemberVisibility.InstanceOnly, null)));
    }

    private ClassType Meeting(params AbstractType[] contracts)
    {
        var argument = fragment.Class("Argument");
        argument.BaseAbstractTypes.AddRange(contracts);
        return argument;
    }

    private Method Default(ClassType lister)
    {
        var contract = fragment.Abstract("ITaker");
        lister.BaseAbstractTypes.Add(contract);
        var declared = Take(contract, first);
        var slot = new Method(declared.Name, declared.ReturnType, declared.ParametersList, declared.Modifiers)
        {
            DeclarationNode = declared.DeclarationNode,
            DeclaringType = contract,
            Scope = declared.Scope,
            Body = HandBuiltModel.Block(),
        };
        slot.TypeParametersList.AddRange(declared.TypeParametersList);
        contract.MethodsList[0] = slot;
        return slot;
    }

    private Method Take(MemberType owner, IMistType bound)
    {
        var item = new TypeParameter("U", 0, new Scope(null), null);
        item.ConstraintsList.Add(new TypeConstraint(bound));
        var method = DeclarationFragments.Method(owner, "Take", fragment.Built.Type("String"), item);
        method.TypeParametersList.Add(item);
        return method;
    }
}