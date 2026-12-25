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
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class SlotBasesDiscoveryDecisionTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly StructType tag;
    private readonly Field id;

    public SlotBasesDiscoveryDecisionTests()
    {
        tag = (StructType)HandBuiltSlots.Generic(HandBuiltModel.Struct("Tag<>"), "N", slots.Int);
        id = PublicField("Id", slots.Int, tag);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AMemberReachedThroughAValueRoutedDeclarationsClosingTakesNoBase(bool routed)
    {
        var unknown = slots.Closed(tag, UnknownType.Instance);
        var read = new MemberAccessExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(unknown, "t"), id.Name, slots.Int,
            member: new FieldResult(id, tag, []));
        using var routes = SlotRoutes.Enter(routed ? tag.TypeParametersList : []);

        var discovered = SlotBases.Discover(Program(new ExpressionStatement(read)));

        Assert.Equal(!routed, discovered.Based.Contains(tag));
        var forwarded = discovered.Forwarded.GetValueOrDefault(tag)?.Select(forward => forward.Member).ToList() ?? [];
        Assert.Equal(routed ? [] : [id], forwarded);
    }

    [Theory]
    [InlineData("interned", false)]
    [InlineData("local", true)]
    [InlineData("parameter", true)]
    [InlineData("tuple element", true)]
    [InlineData("optional", false)]
    public void AUnionThatIsWrittenWithAClosingOfUnknownGivesTheDeclarationItsBase(string place, bool based)
    {
        var built = slots.Refinements.Built;
        var other = built.Type(place == "optional" ? "Void" : "String");
        var union = built.Interner.GetOrCreateUnionType([slots.Closed(tag, UnknownType.Instance), other]);
        var written = place == "tuple element" ? new TupleType([union, slots.Int]) : union;
        using var routes = SlotRoutes.Enter([]);

        if(place == "parameter")
        {
            var owner = HandBuiltModel.Class("Owner");
            owner.MethodsList.Add(new Method("Take", built.Type("Void"), [new Parameter("value", written)], DeclarationFragments.Public) { DeclaringType = owner });
            _ = built.Model.RegisterType(owner);
        }

        var program = place is "parameter" or "interned" ? Program() : Program(new LocalDeclarationStatement(new LocalVariable("x", written), null));

        Assert.Equal(based, SlotBases.Discover(program).Based.Contains(tag));
    }

    [Fact]
    public void AStructBindingLentToAnObjectLocationStaysHeldAsAnObjectWhenLaterLentToItsBase()
    {
        var unknown = slots.Closed(tag, UnknownType.Instance);
        var t = new LocalVariable("t", unknown);
        var test = Binding(unknown, t);
        var erased = Lend("Erase", t, UnknownType.Instance, ByRefDirection.Ref);
        var nominal = Lend("Keep", t, unknown, ByRefDirection.Ref);

        var discovered = SlotBases.Discover(Program(test, erased, nominal));

        Assert.Equal([t], discovered.Copied);
        Assert.Equal([t], discovered.Held);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AClassBindingIsHeldAsAnObjectOnlyWhenLentToAnObjectLocation(bool erased)
    {
        var box = HandBuiltSlots.Generic(HandBuiltModel.Class("Box<>"), "N", slots.Int);
        var unknown = slots.Closed(box, UnknownType.Instance);
        var b = new LocalVariable("b", unknown);
        Statement[] loans = erased
            ? [Lend("Keep", b, unknown, ByRefDirection.Ref), Lend("Erase", b, UnknownType.Instance, ByRefDirection.Ref)]
            : [Lend("Keep", b, unknown, ByRefDirection.Ref)];

        var discovered = SlotBases.Discover(Program([Binding(unknown, b), .. loans]));

        Assert.Equal([b], discovered.Bound);
        Assert.Empty(discovered.Copied);
        Assert.Equal(erased ? [b] : [], discovered.Held);
    }

    [Fact]
    public void AStructBindingPassedByValueIsNotLentSoItKeepsItsNominalStorage()
    {
        var unknown = slots.Closed(tag, UnknownType.Instance);
        var t = new LocalVariable("t", unknown);

        var discovered = SlotBases.Discover(Program(Binding(unknown, t), Lend("Pass", t, UnknownType.Instance, ByRefDirection.None)));

        Assert.Equal([t], discovered.Bound);
        Assert.Equal([t], discovered.Copied);
        Assert.Empty(discovered.Held);
    }

    [Theory]
    [InlineData("read", false)]
    [InlineData("assignment", true)]
    [InlineData("compound", true)]
    public void APropertyForwarderDeclaresASetterOnlyWhenAnAssignmentWritesThroughTheBase(string form, bool writes)
    {
        var count = new Property("Count", slots.Int, DeclarationFragments.Public)
        {
            DeclaringType = tag,
            Getter = new PropertyAccessor { Accessibility = Accessibility.Public },
            Setter = new PropertyAccessor { Accessibility = Accessibility.Public },
        };
        tag.PropertiesList.Add(count);
        var unknown = slots.Closed(tag, UnknownType.Instance);
        var target = new MemberAccessExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(unknown, "t"), count.Name, slots.Int,
            member: new PropertyResult(count, tag, []));
        var one = HandBuiltModel.Literal(slots.Int, 1);
        Expression body = form switch
        {
            "read" => target,
            "assignment" => new AssignmentExpression(HandBuiltModel.Node(), target, one, slots.Int),
            "compound" => new CompoundAssignmentExpression(HandBuiltModel.Node(), target, BinaryOperatorKind.Add, one, slots.Int, null, IncrementForm.None),
            _ => throw new ArgumentOutOfRangeException(nameof(form)),
        };

        var discovered = SlotBases.Discover(Program(new ExpressionStatement(body)));

        var forward = Assert.Single(discovered.Forwarded[tag]);
        Assert.Same(count, forward.Member);
        Assert.Equal(writes, forward.WritesProperty);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AFromEndIndexForwardsTheCountBesideItsIndexer(bool fromEnd)
    {
        var count = new Property("Count", slots.Int, DeclarationFragments.Public) { DeclaringType = tag };
        var indexer = new Indexer(slots.Int, [new Parameter("i", slots.Int)], DeclarationFragments.Public) { DeclaringType = tag };
        tag.PropertiesList.Add(count);
        var index = new IndexExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(slots.Closed(tag, UnknownType.Instance), "t"),
            HandBuiltModel.Literal(slots.Int, 1), slots.Int)
        {
            Indexer = indexer,
            FromEnd = fromEnd ? new CountedIndexer(indexer, slots.Int, count) : null,
        };

        var discovered = SlotBases.Discover(Program(new ExpressionStatement(index)));

        object[] expected = fromEnd ? [indexer, count] : [indexer];
        Assert.Equal(expected, discovered.Forwarded[tag].Select(forward => forward.Member));
    }

    [Fact]
    public void EveryClosingAPatternsMemberReadsYieldHasItsDeclarationBasedUnlessItIsValueRouted()
    {
        var first = (ClassType)HandBuiltSlots.Generic(HandBuiltModel.Class("First<>"), "M", slots.Int);
        var second = (StructType)HandBuiltSlots.Generic(HandBuiltModel.Struct("Second<>"), "M", slots.Int);
        var routedLeaf = (ClassType)HandBuiltSlots.Generic(HandBuiltModel.Class("Routed<>"), "M", slots.Int);
        var slot = tag.TypeParametersList[0];
        var reads = new MemberType[] { first, second, routedLeaf }
            .Select(leaf => MemberRead(PublicField($"Of{leaf.Name.TrimEnd('<', '>')}", slots.Closed(leaf, slot), tag), Unknown(leaf)))
            .ToList();
        var unknown = slots.Closed(tag, UnknownType.Instance);
        var pattern = new PropertyPattern(HandBuiltModel.Node(), unknown, reads);
        using var routes = SlotRoutes.Enter(routedLeaf.TypeParametersList);

        var discovered = SlotBases.Discover(Program(Test(unknown, pattern)));

        Assert.Contains(tag, discovered.Based);
        Assert.Contains(first, discovered.Based);
        Assert.Contains(second, discovered.Based);
        Assert.DoesNotContain(routedLeaf, discovered.Based);
    }

    [Fact]
    public void ATypeImplementingAnAbstractAtTwoClosingsAnswersItsCountWhereOnlyAPatternsMemberReadBasesTheAbstract()
    {
        var sized = (AbstractType)HandBuiltSlots.Generic(new AbstractType("ISized<>", "Probe", new Scope(null), null, null), "N", slots.Int);
        var both = HandBuiltModel.Class("Both");
        var one = slots.Closed(sized, slots.Literal(1));
        var two = slots.Closed(sized, slots.Literal(2));
        both.BaseAbstractTypes.AddRange([one, two]);
        _ = slots.Refinements.Built.Model.RegisterType(both);
        var shape = PublicField("Shape", slots.Closed(sized, tag.TypeParametersList[0]), tag);
        var unknown = slots.Closed(tag, UnknownType.Instance);
        var pattern = new PropertyPattern(HandBuiltModel.Node(), unknown, [MemberRead(shape, Unknown(sized))]);

        var discovered = SlotBases.Discover(Program(Test(unknown, pattern)));

        Assert.Contains(sized, discovered.Based);
        var aggregate = Assert.Single(discovered.Aggregates[both]);
        Assert.Same(sized, aggregate.Abstract);
        Assert.Equal([one.FullyQualifiedName, two.FullyQualifiedName], aggregate.Closings.Select(closing => closing.FullyQualifiedName));
    }

    private ConstructedType Unknown(MemberType definition)
    {
        return slots.Closed(definition, slots.Refinements.Built.Interner.GetOrCreateUnknownValue(slots.Int));
    }

    private static PropertySubpattern MemberRead(Field field, IMistType memberType)
    {
        return new PropertySubpattern(HandBuiltModel.Node(), field.Name, new CatchAllPattern(HandBuiltModel.Node(), memberType, null), memberType,
            new FieldResult(field, field.DeclaringType!, []));
    }

    private static Field PublicField(string name, IMistType type, MemberType declaring)
    {
        var field = new Field(name, type, OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = declaring };
        ((ConcreteType)declaring).FieldsList.Add(field);
        return field;
    }

    private ExpressionStatement Test(IMistType subject, Pattern pattern)
    {
        return new ExpressionStatement(new IsPatternExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(subject, "value"), pattern, slots.Refinements.Bool));
    }

    private ExpressionStatement Binding(IMistType closing, LocalVariable binding)
    {
        return Test(UnknownType.Instance, new TypeTestPattern(HandBuiltModel.Node(), closing, binding));
    }

    private ExpressionStatement Lend(string name, LocalVariable local, IMistType target, ByRefDirection direction)
    {
        var parameter = new Parameter("slot", target, new ParameterModifier(false, direction != ByRefDirection.None, OwnershipKind.Unrestricted, direction));
        var method = new Method(name, slots.Int, [parameter], default);
        return new ExpressionStatement(new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), method),
            [HandBuiltRefinements.Read(local)], slots.Int, method, [target]));
    }

    private ProgramModelClass Program(params Statement[] statements)
    {
        var built = slots.Refinements.Built;
        built.Model.AddSelfAssembly("Probe").CompilationUnits.Add(new CompilationUnit
        {
            SourcePath = "hand-built.mist",
            HasTopLevelStatements = true,
            TopLevelMethod = new Method("Run", built.Type("Void"), [], DeclarationFragments.Public)
            {
                Body = HandBuiltModel.Block(statements),
            },
        });

        return built.Model;
    }
}