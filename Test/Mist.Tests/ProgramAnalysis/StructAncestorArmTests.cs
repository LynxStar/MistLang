using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// A test of a struct the value's own struct inherits passes every value, as a test of its own type does
/// (struct-inheritance Requirement 4), so an arm after an unrefined one is unreachable (switch-expressions Requirement 7.1).
/// </summary>
[Trait("Tier", "1")]
public sealed class StructAncestorArmTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly StructType root = HandBuiltModel.Struct("Root");
    private readonly StructType middle = HandBuiltModel.Struct("Middle");
    private readonly StructType leaf = HandBuiltModel.Struct("Leaf");
    private readonly Property id;

    public StructAncestorArmTests()
    {
        middle.BaseType = root;
        leaf.BaseType = middle;
        id = new Property("Id", slots.Int, new MemberModifiers()) { DeclaringType = root, Getter = new PropertyAccessor { IsAuto = true } };
    }

    [Theory]
    [InlineData("parent")]
    [InlineData("grandparent")]
    [InlineData("bound")]
    [InlineData("empty-property-pattern")]
    [InlineData("tuple-element")]
    [InlineData("struct-member")]
    [InlineData("known-closing")]
    [InlineData("unknown-closing")]
    [InlineData("implemented-abstract")]
    [InlineData("abstract-an-ancestor-implements-through-another")]
    [InlineData("abstract-in-a-tuple-element")]
    public void AnArmAfterAnUnrefinedStructAncestorTest_IsUnreachable(string shape)
    {
        var (input, earlier, _) = Arms(shape);
        var finding = PatternAnalyzer.ArmFinding(earlier, Test(input), input, slots.Refinements.Built.Interner);
        Assert.True(finding?.Number.Value == "MIST0199", $"{shape}: {finding?.Number.Value ?? "silence"}");
    }

    [Theory]
    [InlineData("class-ancestor")]
    [InlineData("checked-member")]
    [InlineData("descendant")]
    [InlineData("unrelated")]
    [InlineData("other-closing-of-unknown")]
    [InlineData("other-known-closing")]
    [InlineData("class-member")]
    [InlineData("other-closing-of-an-abstract")]
    [InlineData("abstract-closed-by-value")]
    [InlineData("abstract-a-class-implements")]
    public void AnArmSomeValueStillReachesPastTheAncestorTest_StaysSilent(string shape)
    {
        var (input, earlier, later) = Arms(shape);
        var finding = PatternAnalyzer.ArmFinding(earlier, later, input, slots.Refinements.Built.Interner);
        Assert.True(finding is null, $"{shape}: {finding?.Number.Value}");
    }

    private (IMistType Input, Pattern[] Earlier, Pattern Later) Arms(string shape)
    {
        var tag = (StructType)HandBuiltSlots.Generic(HandBuiltModel.Struct("Tag<>"), "N", slots.Int);
        var sub = (StructType)HandBuiltSlots.Generic(HandBuiltModel.Struct("Sub<>"), "M", slots.Int);
        sub.BaseType = slots.Closed(tag, sub.TypeParametersList[0]);
        var classBase = HandBuiltModel.Class("CBase");
        var classDerived = HandBuiltModel.Class("CDer", classBase);
        var pair = slots.Refinements.Built.Interner.GetOrCreateTupleType([leaf, slots.Int]);
        var holder = HandBuiltModel.Struct("Holder");
        var boxed = HandBuiltModel.Class("Box");
        var holds = new DeclarationFragments().Abstract("IHold");
        var deep = new DeclarationFragments().Abstract("IDeep");
        deep.BaseAbstractTypes.Add(holds);
        root.BaseAbstractTypes.Add(deep);
        classDerived.BaseAbstractTypes.Add(holds);
        var keyed = new DeclarationFragments().Abstract("IKeyed");
        keyed.TypeParametersList.Add(new TypeParameter("T", 0, keyed.Scope, keyed));
        var sized = new DeclarationFragments().Abstract("ISized");
        sized.TypeParametersList.Add(new TypeParameter("N", 0, sized.Scope, sized) { IsDependent = true, Domain = (MistType)slots.Int });
        root.BaseAbstractTypes.Add(slots.Closed(keyed, slots.Int));
        root.BaseAbstractTypes.Add(slots.Closed(sized, slots.Literal(3)));

        return shape switch
        {
            "parent" => (middle, [Test(root)], Any(middle)),
            "grandparent" => (leaf, [Test(root)], Any(leaf)),
            "bound" => (leaf, [new TypeTestPattern(HandBuiltModel.Node(), middle, new LocalVariable("b", middle))], Any(leaf)),
            "empty-property-pattern" => (leaf, [new PropertyPattern(HandBuiltModel.Node(), root, [], typeTest: Test(root))], Any(leaf)),
            "tuple-element" => (pair, [new TuplePattern(HandBuiltModel.Node(), [Test(root), Any(slots.Int)], pair, null, null)], Any(pair)),
            "struct-member" => (holder, [Holding(holder, Test(root))], Any(holder)),
            "known-closing" => (slots.Closed(sub, slots.Literal(4)), [Test(slots.Closed(tag, slots.Literal(4)))], Any(slots.Closed(sub, slots.Literal(4)))),
            "unknown-closing" => (slots.Closed(sub, UnknownType.Instance), [Test(slots.Closed(tag, UnknownType.Instance))], Any(slots.Closed(sub, UnknownType.Instance))),
            "implemented-abstract" => (root, [Test(slots.Closed(keyed, slots.Int))], Any(root)),
            "abstract-an-ancestor-implements-through-another" => (leaf, [Test(holds)], Any(leaf)),
            "abstract-in-a-tuple-element" => (pair, [new TuplePattern(HandBuiltModel.Node(), [Test(holds), Any(slots.Int)], pair, null, null)], Any(pair)),
            "other-closing-of-an-abstract" => (root, [Test(slots.Closed(keyed, slots.Refinements.String))], Any(root)),
            "abstract-closed-by-value" => (root, [Test(slots.Closed(sized, slots.Literal(3)))], Any(root)),
            "abstract-a-class-implements" => (classDerived, [Test(holds)], Any(classDerived)),
            "class-ancestor" => (classDerived, [Test(classBase)], Any(classDerived)),
            "checked-member" => (leaf, [Checked(root)], Any(leaf)),
            "descendant" => (root, [Test(leaf)], Any(root)),
            "unrelated" => (leaf, [Test(HandBuiltModel.Struct("Other"))], Any(leaf)),
            "other-closing-of-unknown" => (slots.Closed(sub, UnknownType.Instance), [Test(slots.Closed(tag, slots.Literal(5)))], Any(slots.Closed(sub, UnknownType.Instance))),
            "other-known-closing" => (slots.Closed(sub, slots.Literal(4)), [Test(slots.Closed(tag, slots.Literal(5)))], Any(slots.Closed(sub, slots.Literal(4)))),
            "class-member" => (boxed, [Holding(boxed, Test(root))], Any(boxed)),
            _ => throw new ArgumentOutOfRangeException(nameof(shape)),
        };
    }

    private PropertyPattern Checked(IMistType tested)
    {
        var subpattern = new PropertySubpattern(HandBuiltModel.Node(), "Id", slots.Refinements.Compare(slots.Int, ComparisonKind.Equal, 1), slots.Int, new PropertyResult(id, tested, []));
        return new PropertyPattern(HandBuiltModel.Node(), tested, [subpattern], typeTest: Test(tested));
    }

    private PropertyPattern Holding(MemberType owner, Pattern inner)
    {
        var member = new Property("Inner", leaf, new MemberModifiers()) { DeclaringType = owner, Getter = new PropertyAccessor { IsAuto = true } };
        var subpattern = new PropertySubpattern(HandBuiltModel.Node(), "Inner", inner, leaf, new PropertyResult(member, owner, []));
        return new PropertyPattern(HandBuiltModel.Node(), owner, [subpattern]);
    }

    private static TypeTestPattern Test(IMistType type)
    {
        return new TypeTestPattern(HandBuiltModel.Node(), type, null);
    }

    private static CatchAllPattern Any(IMistType type)
    {
        return new CatchAllPattern(HandBuiltModel.Node(), type, null);
    }
}