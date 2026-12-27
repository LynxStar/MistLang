using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class ClosingExpansionTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [InlineData(8)]
    [InlineData(10)]
    [InlineData(12)]
    public void EachGrowingCallSiteContributesOneRecursiveRootExpansion(int sites)
    {
        var method = DeclarationFragments.Method(HandBuiltModel.Class("Program"), "Grow", HandBuiltModel.Struct("Void"));
        var parameter = DeclarationFragments.Parameter(method, method.Scope, "T");
        var (marker, markerUses) = MarkExpansions(method, parameter);
        List<ClosingUse> uses = [.. markerUses];
        for(var index = 0; index < sites; index++)
        {
            var wrapper = HandBuiltModel.Class($"Wrapper{index}<>");
            _ = DeclarationFragments.Parameter(wrapper, wrapper.Scope, "T");
            uses.Add(new CallableUse(new MemberClosing(method.Scope, TypeSubstitution.ForMethod(method, [new ConstructedType(wrapper, [parameter])]),
                HandBuiltModel.Node(21 + index), method.Scope)));
        }

        var seed = new CallableUse(new MemberClosing(method.Scope, TypeSubstitution.ForMethod(method, [HandBuiltModel.Struct("Int32")]), HandBuiltModel.Node(10)));
        var reached = new DeclarationClosings(CloneDerivation.Empty, new ClosingDependencies(uses), new TypeInterner()).Reach([seed]);

        Assert.Equal(sites + 1, reached.Where(use => use.Type is ConstructedType type && ReferenceEquals(type.Definition, marker)).Take(sites + 2).Count());
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [InlineData(8)]
    [InlineData(12)]
    public void EachGrowingParameterContributesOneRecursiveExpansion(int count)
    {
        var method = DeclarationFragments.Method(HandBuiltModel.Class("Program"), "Grow", HandBuiltModel.Struct("Void"));
        var parameters = Enumerable.Range(0, count).Select(index => DeclarationFragments.Parameter(method, method.Scope, $"T{index}")).ToArray();
        var (marker, uses) = MarkEveryExpansion(method, parameters);
        var wrapper = HandBuiltModel.Class("Wrapper<>");
        _ = DeclarationFragments.Parameter(wrapper, wrapper.Scope, "T");
        for(var site = 0; site < count; site++)
        {
            var arguments = parameters.Select((parameter, index) => index == site ? new ConstructedType(wrapper, [parameter]) : (IMistType)parameter).ToArray();
            uses.Add(new CallableUse(new MemberClosing(method.Scope, TypeSubstitution.ForMethod(method, arguments), HandBuiltModel.Node(21 + site), method.Scope)));
        }

        var integers = Enumerable.Repeat<IMistType>(HandBuiltModel.Struct("Int32"), count).ToArray();
        var seed = new CallableUse(new MemberClosing(method.Scope, TypeSubstitution.ForMethod(method, integers), HandBuiltModel.Node(10)));
        var reached = new DeclarationClosings(CloneDerivation.Empty, new ClosingDependencies(uses), new TypeInterner()).Reach([seed]);

        Assert.Equal(count + 1, reached.Where(use => use.Type is ConstructedType type && ReferenceEquals(type.Definition, marker)).Take(count + 2).Count());
    }

    [Fact]
    public void ARecursionThatOnlyPermutesArgumentsJudgesEveryClosing()
    {
        var method = DeclarationFragments.Method(HandBuiltModel.Class("Program"), "Grow", HandBuiltModel.Struct("Void"));
        var first = DeclarationFragments.Parameter(method, method.Scope, "A");
        var second = DeclarationFragments.Parameter(method, method.Scope, "B");
        var (marker, uses) = MarkEveryExpansion(method, [first, second]);
        uses.Add(new CallableUse(new MemberClosing(method.Scope, TypeSubstitution.ForMethod(method, [first, HandBuiltModel.Class("Other")]), HandBuiltModel.Node(21), method.Scope)));
        uses.Add(new CallableUse(new MemberClosing(method.Scope, TypeSubstitution.ForMethod(method, [second, first]), HandBuiltModel.Node(22), method.Scope)));
        uses.Add(new CallableUse(new MemberClosing(method.Scope, TypeSubstitution.ForMethod(method, [second, second]), HandBuiltModel.Node(23), method.Scope)));
        var text = HandBuiltModel.Class("String");
        var seed = new CallableUse(new MemberClosing(method.Scope, TypeSubstitution.ForMethod(method, [HandBuiltModel.Struct("Int32"), text]), HandBuiltModel.Node(10)));

        var reached = new DeclarationClosings(CloneDerivation.Empty, new ClosingDependencies(uses), new TypeInterner()).Reach([seed]);

        Assert.Contains(reached, use => use.Type is ConstructedType type && ReferenceEquals(type.Definition, marker)
            && type.TypeArguments.All(argument => ReferenceEquals(argument, text)));
    }

    [Fact]
    public void AnonymousGrowthExpandsOneRecursiveShape()
    {
        var method = DeclarationFragments.Method(HandBuiltModel.Class("Program"), "Grow", HandBuiltModel.Struct("Void"));
        var parameter = DeclarationFragments.Parameter(method, method.Scope, "T");
        var (marker, markerUses) = MarkExpansions(method, parameter);
        var recursive = new CallableUse(new MemberClosing(method.Scope,
            TypeSubstitution.ForMethod(method, [new AnonymousType(["A"], [parameter])]), HandBuiltModel.Node(21), method.Scope));
        ClosingUse[] uses = [.. markerUses, recursive];
        var seed = new CallableUse(new MemberClosing(method.Scope, TypeSubstitution.ForMethod(method, [HandBuiltModel.Struct("Int32")]), HandBuiltModel.Node(10)));

        var reached = new DeclarationClosings(CloneDerivation.Empty, new ClosingDependencies(uses), new TypeInterner()).Reach([seed]);

        Assert.Equal(2, reached.Where(use => use.Type is ConstructedType type && ReferenceEquals(type.Definition, marker)).Take(3).Count());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GrowingPacksExpandOnlyTheirDistinctRecursiveRootShapes(bool nested)
    {
        var method = DeclarationFragments.Method(HandBuiltModel.Class("Program"), "Grow", HandBuiltModel.Struct("Void"));
        var pack = DeclarationFragments.Parameter(method, method.Scope, "Ts");
        pack.PackKind = TypePackKind.Unbracketed;
        var (marker, markerUses) = MarkExpansions(method, pack);
        var domain = HandBuiltModel.Class("Pack");
        var integer = HandBuiltModel.Struct("Int32");
        var tag = HandBuiltModel.Class("Tag<>");
        var tagPack = DeclarationFragments.Parameter(tag, tag.Scope, "Ts");
        tagPack.PackKind = TypePackKind.Unbracketed;
        var spread = new SpreadType(pack);
        var argument = nested
            ? new LiftedType(domain, new TypePackValue([new ConstructedType(tag, [pack]), integer]))
            : new LiftedType(domain, new TypePackValue([spread, integer]));
        var recursive = new CallableUse(new MemberClosing(method.Scope,
            TypeSubstitution.ForMethod(method, [argument]), HandBuiltModel.Node(21), method.Scope));
        ClosingUse[] uses = [.. markerUses, recursive];
        var seed = new CallableUse(new MemberClosing(method.Scope,
            TypeSubstitution.ForMethod(method, [new LiftedType(domain, new TypePackValue([integer]))]), HandBuiltModel.Node(10)));

        var reached = new DeclarationClosings(CloneDerivation.Empty, new ClosingDependencies(uses), new TypeInterner()).Reach([seed]);

        Assert.Equal(2, reached.Where(use => use.Type is ConstructedType type && ReferenceEquals(type.Definition, marker)).Take(3).Count());
    }

    private static (ClassType Marker, List<ClosingUse> Uses) MarkEveryExpansion(Method method, TypeParameter[] parameters)
    {
        var helper = DeclarationFragments.Method(HandBuiltModel.Class("Helper"), "Mark", HandBuiltModel.Struct("Void"));
        var arguments = parameters.Select(parameter => (IMistType)DeclarationFragments.Parameter(helper, helper.Scope, parameter.Name)).ToArray();
        var marker = HandBuiltModel.Class("Marker<>");
        foreach(var parameter in parameters)
        {
            _ = DeclarationFragments.Parameter(marker, marker.Scope, parameter.Name);
        }

        return (marker,
        [
            new CallableUse(new MemberClosing(helper.Scope, TypeSubstitution.ForMethod(helper, parameters), HandBuiltModel.Node(20), method.Scope)),
            new TypeUse(new ConstructedType(marker, arguments), HandBuiltModel.Node(20), helper.Scope),
        ]);
    }

    private static (ClassType Marker, ClosingUse[] Uses) MarkExpansions(Method method, TypeParameter parameter)
    {
        var helper = DeclarationFragments.Method(HandBuiltModel.Class("Helper"), "Mark", HandBuiltModel.Struct("Void"));
        var argument = DeclarationFragments.Parameter(helper, helper.Scope, "T");
        var marker = HandBuiltModel.Class("Marker<>");
        _ = DeclarationFragments.Parameter(marker, marker.Scope, "T");
        return (marker,
        [
            new CallableUse(new MemberClosing(helper.Scope, TypeSubstitution.ForMethod(helper, [parameter]), HandBuiltModel.Node(20), method.Scope)),
            new TypeUse(new ConstructedType(marker, [argument]), HandBuiltModel.Node(20), helper.Scope),
        ]);
    }
}