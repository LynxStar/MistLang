using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

public sealed class NominalBasePropertyPatternTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly StructType root;
    private readonly Field id;

    public NominalBasePropertyPatternTests()
    {
        root = (StructType)Generic(HandBuiltModel.Struct("Root<>"));
        id = new Field("Id", slots.Int, OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = root };
        root.FieldsList.Add(id);
    }

    [Theory]
    [InlineData(false, false, "ǀRef_Id")]
    [InlineData(false, true, null)]
    [InlineData(true, false, null)]
    [Trait("Tier", "1")]
    public void OnlyTheNominalBaseUsesTheForwarderName(bool literal, bool routed, string? expected)
    {
        var closing = slots.Closed(root, literal ? slots.Literal(4) : UnknownType.Instance);
        var read = ReadId();
        var pattern = new PropertyPattern(HandBuiltModel.Node(), closing, [read]);
        using var routes = SlotRoutes.Enter(routed ? root.TypeParametersList : []);
        using var bases = SlotBases.Enter([root], []);

        Assert.Equal(expected, BaseMembers.PatternForwarder(pattern, read));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void DiscoveryForwardsFieldsAndPropertiesReadOnlyByPatterns()
    {
        var count = new Property("Count", slots.Int, DeclarationFragments.Public)
        {
            DeclaringType = root,
            Getter = new PropertyAccessor { Accessibility = Accessibility.Public },
        };
        root.PropertiesList.Add(count);
        var closing = slots.Closed(root, UnknownType.Instance);
        var members = new PropertyPattern(HandBuiltModel.Node(), closing,
            [ReadId(), Read("Count", new PropertyResult(count, root, []))]);

        using var bases = SlotBases.Enter(ModelWithTest(closing, members).Model);

        Assert.Collection(SlotBases.Forwards(root), forward => Assert.Same(id, forward.Member), forward => Assert.Same(count, forward.Member));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void DiscoveryForwardsTheConjunctsReadOnTheTestedAncestor()
    {
        var leaf = (StructType)Generic(HandBuiltModel.Struct("Leaf<>"));
        var inherited = slots.Closed(root, leaf.TypeParametersList[0]);
        leaf.BaseType = inherited;
        var tested = slots.Closed(root, UnknownType.Instance);
        var subject = slots.Closed(leaf, UnknownType.Instance);
        var members = new PropertyPattern(HandBuiltModel.Node(), subject, [ReadId(inherited)]);
        var conjunction = new ConjunctionPattern(HandBuiltModel.Node(), subject,
            [new TypeTestPattern(HandBuiltModel.Node(), tested, null), members]);

        using var bases = SlotBases.Enter(ModelWithTest(subject, conjunction).Model);

        Assert.Same(tested, SlotBases.Matched(members));
        Assert.Same(id, Assert.Single(SlotBases.Forwards(root)).Member);
        Assert.Empty(SlotBases.Forwards(leaf));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Tier", "2")]
    public void DiscoveryFollowsTheTestedSubjectAcrossGroupedConjuncts(bool isStruct)
    {
        var ancestor = (ConcreteType)Generic(isStruct ? HandBuiltModel.Struct("Ancestor<>") : HandBuiltModel.Class("Ancestor<>"));
        var derived = (ConcreteType)Generic(isStruct ? HandBuiltModel.Struct("Derived<>") : HandBuiltModel.Class("Derived<>"));
        var inherited = slots.Closed(ancestor, derived.TypeParametersList[0]);
        derived.BaseType = inherited;
        var first = new Field("First", slots.Int, OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = ancestor };
        var second = new Field("Second", slots.Int, OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = ancestor };
        ancestor.FieldsList.AddRange([first, second]);
        var tested = slots.Closed(ancestor, UnknownType.Instance);
        var subject = slots.Closed(derived, UnknownType.Instance);
        var inside = new PropertyPattern(HandBuiltModel.Node(), subject, [Read(first.Name, new FieldResult(first, ancestor, [inherited]))]);
        var after = new PropertyPattern(HandBuiltModel.Node(), subject, [Read(second.Name, new FieldResult(second, ancestor, [inherited]))]);
        var group = new ConjunctionPattern(HandBuiltModel.Node(), subject, [new TypeTestPattern(HandBuiltModel.Node(), tested, null), inside]);
        var conjunction = new ConjunctionPattern(HandBuiltModel.Node(), subject, [group, after]);

        using var bases = SlotBases.Enter(ModelWithTest(subject, conjunction).Model);

        Assert.Same(tested, SlotBases.Matched(inside));
        Assert.Same(isStruct ? subject : tested, SlotBases.Matched(after));
        Assert.Equal(isStruct ? [first] : new[] { first, second }, SlotBases.Forwards(ancestor).Select(forward => forward.Member));
        Assert.Equal(isStruct ? [second] : Array.Empty<Field>(), SlotBases.Forwards(derived).Select(forward => forward.Member));
    }

    private MemberType Generic(MemberType type)
    {
        type.Modifiers = DeclarationFragments.Public;
        return HandBuiltSlots.Generic(type, "N", slots.Int);
    }

    private PropertySubpattern ReadId(params ConstructedType[] path)
    {
        return Read("Id", new FieldResult(id, root, path));
    }

    private PropertySubpattern Read(string name, LookupResult member)
    {
        var zero = new ComparisonPattern(HandBuiltModel.Node(), slots.Int, ComparisonKind.Equal, HandBuiltModel.Literal(slots.Int, 0));
        return new PropertySubpattern(HandBuiltModel.Node(), name, zero, slots.Int, member);
    }

    private HandBuiltModel ModelWithTest(IMistType subject, Pattern pattern)
    {
        var built = new HandBuiltModel();
        var expression = new IsPatternExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(subject, "value"), pattern, slots.Refinements.Bool);
        built.Model.AddSelfAssembly("Probe").CompilationUnits.Add(new CompilationUnit
        {
            SourcePath = "hand-built.mist",
            HasTopLevelStatements = true,
            TopLevelMethod = new Method("Run", built.Type("Void"), [], DeclarationFragments.Public)
            {
                Body = HandBuiltModel.Block(new ExpressionStatement(expression)),
            },
        });
        return built;
    }
}