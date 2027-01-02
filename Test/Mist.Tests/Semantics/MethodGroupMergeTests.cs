using System.Reflection;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class MethodGroupMergeTests
{
    private readonly DeclarationFragments fragment = new();
    private readonly ClassType integer;
    private readonly ClassType text;

    public MethodGroupMergeTests()
    {
        integer = fragment.Built.Type("Int32");
        text = fragment.Built.Type("String");
    }

    [Fact]
    public void AnOverloadSetListsTheNearestGroupFirstAndEachDepthInTheOrderFound()
    {
        var owner = fragment.Class("Owner");
        var methods = Enumerable.Range(0, 5).Select(arity => Pick(owner, [.. Enumerable.Repeat(integer, arity)])).ToArray();

        var group = Resolve(null, ([methods[4]], 2, null), ([methods[1], methods[0]], 1, null), ([methods[2]], 1, null), ([methods[3]], 0, null));

        Assert.Equal([methods[3], methods[1], methods[0], methods[2], methods[4]], group.Methods);
        Assert.Null(group.Paths);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TwoDeclarationsOfOneSignatureAtOneDepthKeepTheFirstAndItsPath(bool isAbstract)
    {
        MemberType left = isAbstract ? fragment.Abstract("ILeft") : fragment.Class("Left");
        MemberType right = isAbstract ? fragment.Abstract("IRight") : fragment.Class("Right");
        var first = Pick(left, integer);
        var path = Path(left);

        var group = Resolve(null, ([first], 1, path), ([Pick(right, integer)], 1, Path(right)));

        AssertOnly(first, path, group);
    }

    [Fact]
    public void TheFarthestOfThreeClassDeclarationsStandsWithItsOwnPath()
    {
        var near = fragment.Class("Near");
        var middle = fragment.Class("Middle");
        var far = fragment.Class("Far");
        var inherited = Pick(far, integer);
        IReadOnlyList<ConstructedType> path = [.. Path(middle), .. Path(far)];

        var group = Resolve(null, ([inherited], 2, path), ([Pick(near, integer)], 0, null), ([Pick(middle, integer)], 1, Path(middle)));

        AssertOnly(inherited, path, group);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    public void AnEmptyGroupStillCountsAsTheNearestDepth(int fieldDepth, bool methodsAlone)
    {
        var owner = fragment.Class("Owner");
        var candidates = new CandidateSet();
        candidates.Add(new MethodGroupResult([]), depth: 0);
        candidates.Add(new MethodGroupResult([Pick(owner, integer)]), depth: 1);
        candidates.Add(new FieldResult(new Field("Pick", integer, OwnershipKind.Unrestricted, DeclarationFragments.Public), owner, []), fieldDepth);

        Assert.Equal(methodsAlone ? typeof(MethodGroupResult) : typeof(AmbiguousResult), candidates.Resolve().GetType());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OneDeclarationReachedAtTwoClosingsIsKeptForEachOnlyThroughATypeParameter(bool closesSignatures)
    {
        var shape = new QualifiedFixture();
        shape.Slot.ParametersList.Add(new("value", shape.Slot.ReturnType));
        IReadOnlyList<ConstructedType> ofInt = [(ConstructedType)shape.OfInt];
        IReadOnlyList<ConstructedType> ofText = [(ConstructedType)shape.OfText];
        var candidates = new CandidateSet(closesSignatures);
        foreach(var path in new[] { ofInt, ofText, [.. ofInt] })
        {
            candidates.Add(Group([shape.Slot], path), depth: 1);
        }

        var group = Assert.IsType<MethodGroupResult>(candidates.Resolve(new TypeParameter("TValue", 0, shape.Concrete.Scope, shape.Concrete)));

        Assert.Same(shape.Slot, group.Methods[0]);
        Assert.Same(ofInt, group.Paths![shape.Slot]);
        Assert.Equal(closesSignatures ? 2 : 1, group.Methods.Count);
        if(closesSignatures)
        {
            Assert.Same(shape.Slot, group.Methods[1].ConstraintDeclaration);
            Assert.Same(ofText, group.Paths[group.Methods[1]]);
        }
    }

    [Theory]
    [InlineData(true, false, 2)]
    [InlineData(false, false, 1)]
    [InlineData(true, true, 1)]
    public void SlotsOfOneSignatureAreBothKeptOnlyBetweenUnrelatedAbstractsWithACondition(bool conditioned, bool related, int kept)
    {
        var left = fragment.Abstract("ILeft");
        var right = fragment.Abstract("IRight");
        if(related)
        {
            left.BaseAbstractTypes.Add(right);
        }

        var first = Generic(left, conditioned: false);
        var second = Generic(right, conditioned);

        var group = Resolve(new TypeParameter("TValue", 0, left.Scope, null), ([first], 1, null), ([second], 2, null));

        Assert.Equal(new[] { first, second }.Take(kept), group.Methods);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OnlyAReadingOfNativeSlotsKeepsTheNearestFillOfOne(bool readsNativeSlots)
    {
        var native = new NativeSlotFragments();
        var projected = NativeSlotFragments.Projected("Keyed");
        var slot = NativeSlotFragments.Slot(projected, "Key", NativeSlotKind.Required, native.Text, Accessibility.Public, native.Int);
        var middle = native.Source("Middle", projected);
        var inherited = native.Member(middle, "Key", native.Text, Accessibility.Public, parameters: native.Int);
        var derived = native.Source("Derived", middle);
        var own = native.Member(derived, "Key", native.Text, Accessibility.Public, parameters: native.Int);
        var candidates = new CandidateSet();
        candidates.Add(new MethodGroupResult([own]), depth: 0);
        candidates.Add(new MethodGroupResult([inherited]), depth: 1);
        candidates.Add(new MethodGroupResult([slot]), depth: 2);

        var result = candidates.Resolve(derived, readsNativeSlots ? native.Built.Interner : null);

        Assert.Same(readsNativeSlots ? own : slot, Assert.Single(Assert.IsType<MethodGroupResult>(result).Methods));
    }

    [Fact]
    public void TheMergeExistsOnlyInTheSelectedTarget()
    {
        var target = typeof(MethodGroupMergeTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;
        var compiler = typeof(CandidateSet).Assembly;
        var selected = typeof(MethodGroups).Assembly;

        Assert.Equal(target, selected.GetName().Name);
        Assert.All(["MethodGroups", "MethodGroupMerge", "MethodCandidate", "StandingMethod", "MergedMethod"], name =>
        {
            var type = $"{typeof(MethodGroups).Namespace}.{name}";
            Assert.NotNull(selected.GetType(type));
            Assert.Equal(ReferenceEquals(selected, compiler), compiler.GetType(type) is not null);
        });
    }

    private static void AssertOnly(Method expected, IReadOnlyList<ConstructedType> path, MethodGroupResult group)
    {
        Assert.Same(expected, Assert.Single(group.Methods));
        var entry = Assert.Single(group.Paths!);
        Assert.Same(expected, entry.Key);
        Assert.Same(path, entry.Value);
    }

    private IReadOnlyList<ConstructedType> Path(MemberType definition)
    {
        return [new ConstructedType(definition, [text])];
    }

    private static Method Pick(MemberType owner, params IMistType[] parameters)
    {
        return DeclarationFragments.Method(owner, "Pick", ErrorType.Instance, parameters);
    }

    private static Method Generic(AbstractType owner, bool conditioned)
    {
        var method = Pick(owner);
        var parameter = DeclarationFragments.Parameter(method, method.Scope, "U");
        method.ParametersList.Add(new("value", parameter));
        if(conditioned)
        {
            parameter.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Class));
        }

        return method;
    }

    private static MethodGroupResult Group(Method[] methods, IReadOnlyList<ConstructedType>? path)
    {
        return new MethodGroupResult(methods, path is null ? null : methods.ToDictionary(method => method, _ => path));
    }

    private static MethodGroupResult Resolve(IMistType? receiver, params (Method[] Methods, int Depth, IReadOnlyList<ConstructedType>? Path)[] found)
    {
        var candidates = new CandidateSet();
        foreach(var (methods, depth, path) in found)
        {
            candidates.Add(Group(methods, path), depth);
        }

        return Assert.IsType<MethodGroupResult>(candidates.Resolve(receiver));
    }
}