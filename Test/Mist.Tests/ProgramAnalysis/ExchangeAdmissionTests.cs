using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class ExchangeAdmissionTests
{
    private readonly HandBuiltRefinements h = new();
    private readonly ClassType owner = HandBuiltModel.Class("Holder");

    [Fact]
    public void TwoElementsOfOneArrayAreSwapped()
    {
        var items = new LocalVariable("items", h.Sequence());
        var swap = Swap(
            h.At(HandBuiltRefinements.Read(items), HandBuiltRefinements.Local(h.Int, "i")),
            h.At(HandBuiltRefinements.Read(items), HandBuiltRefinements.Local(h.Int, "j")));

        Assert.All(Judges, analyzer => Assert.Empty(Analyze(analyzer, swap)));
    }

    [Fact]
    public void ALocalAndAFieldOfOneTypeAreSwapped()
    {
        var swap = Swap(HandBuiltRefinements.Local(h.Int, "a"), FieldOf(HandBuiltRefinements.Local(owner, "holder"), Field("Plain", h.Int)));

        Assert.All(Judges, analyzer => Assert.Empty(Analyze(analyzer, swap)));
    }

    [Fact]
    public void AnOrdinaryLocationSwappedWithItselfIsAdmitted()
    {
        var a = new LocalVariable("a", h.Int);

        Assert.All(Judges, analyzer => Assert.Empty(Analyze(analyzer, Swap(HandBuiltRefinements.Read(a), HandBuiltRefinements.Read(a)))));
    }

    [Theory]
    [InlineData("two-locals")]
    [InlineData("a-field-and-another-local")]
    public void TwoDistinctOwnedLocationsAreSwapped(string shape)
    {
        var node = OwnedSlotFragments.Class("Node", new MemberModifiers { IsOwned = true });
        var next = OwnedSlotFragments.Hold(node, "Next", node);
        var cur = new LocalVariable("cur", node);
        var other = new LocalVariable("other", node);
        Expression left = shape == "two-locals" ? OwnedSlotFragments.Ref(cur) : OwnedSlotFragments.Access(OwnedSlotFragments.Ref(cur), next);
        var swap = Swap(left, OwnedSlotFragments.Ref(other));

        Assert.Empty(h.Built.Analyze(new ExchangeAnalyzer(), HandBuiltModel.Block(HandBuiltRefinements.Evaluate(swap)), types: [node]));
    }

    [Fact]
    public void ATakeThroughARefLocalIsJudgedAsTheRefLocalNotAsWhatItWasBoundTo()
    {
        var nums = new LocalVariable("nums", h.Sequence());
        var i = new LocalVariable("i", h.Int);
        var slot = new LocalVariable("slot", h.Int) { IsRef = true };
        var body = HandBuiltModel.Block(
            new LocalDeclarationStatement(nums, h.Array(3)),
            new LocalDeclarationStatement(i, h.Literal(0L)),
            new LocalDeclarationStatement(slot, h.At(HandBuiltRefinements.Read(nums), HandBuiltRefinements.Read(i))),
            HandBuiltRefinements.Evaluate(HandBuiltRefinements.Assign(HandBuiltRefinements.Read(i), h.Literal(2L))),
            HandBuiltRefinements.Evaluate(HandBuiltRefinements.Assign(HandBuiltRefinements.Read(slot), Taken(h.At(HandBuiltRefinements.Read(nums), HandBuiltRefinements.Read(i))))));

        Assert.Empty(h.Built.Analyze(new ExchangeAnalyzer(), body));
    }

    [Fact]
    public void ATakeOfAnOwnedFieldIntoItsHolderIsAdmitted()
    {
        var node = OwnedSlotFragments.Class("Node", new MemberModifiers { IsOwned = true });
        var optional = h.Built.Interner.GetOrCreateUnionType([node, h.Built.Type("Void")]);
        var next = OwnedSlotFragments.Hold(node, "Next", optional);
        var cur = new LocalVariable("cur", optional);
        var take = HandBuiltRefinements.Assign(OwnedSlotFragments.Ref(cur), Taken(OwnedSlotFragments.Access(OwnedSlotFragments.Ref(cur), next)));

        Assert.Empty(h.Built.Analyze(new ExchangeAnalyzer(), HandBuiltModel.Block(HandBuiltRefinements.Evaluate(take)), types: [node]));
    }

    [Fact]
    public void ATakeOfAnOrdinaryValueIntoAFieldOfItsOwnSourceIsAdmitted()
    {
        var plain = OwnedSlotFragments.Class("Plain", new MemberModifiers());
        var optional = h.Built.Interner.GetOrCreateUnionType([plain, h.Built.Type("Void")]);
        var next = OwnedSlotFragments.Hold(plain, "Next", optional);
        var cur = new LocalVariable("cur", optional);
        var take = HandBuiltRefinements.Assign(OwnedSlotFragments.Access(OwnedSlotFragments.Ref(cur), next), Taken(OwnedSlotFragments.Ref(cur)));

        Assert.Empty(h.Built.Analyze(new ExchangeAnalyzer(), HandBuiltModel.Block(HandBuiltRefinements.Evaluate(take)), types: [plain]));
    }

    [Fact]
    public void ATakeDeclarationOfItsSourcesTypeIsAdmitted()
    {
        var declaration = new LocalDeclarationStatement(new LocalVariable("taken", h.Int), Taken(HandBuiltRefinements.Local(h.Int, "source")));

        Assert.Empty(h.Built.Analyze(new AssignabilityAnalyzer(), HandBuiltModel.Block(declaration)));
    }

    [Fact]
    public void ATakeIntoAnExistingLocationNeedsOnlyItsValueToBeAssignable()
    {
        var take = HandBuiltRefinements.Assign(HandBuiltRefinements.Local(h.Built.Type("Int64"), "wide"), Taken(HandBuiltRefinements.Local(h.Int, "narrow")));

        Assert.Empty(Analyze(new AssignabilityAnalyzer(), take));
        Assert.Empty(Analyze(new ExchangeAnalyzer(), take));
    }

    [Theory]
    [InlineData("optional")]
    [InlineData("void-fill")]
    [InlineData("class-without-constructors")]
    [InlineData("enum-with-a-default-variant")]
    [InlineData("intrinsic")]
    public void ATakeFromADefaultableSourceIsAdmitted(string shape)
    {
        var optional = h.Built.Interner.GetOrCreateUnionType([owner, h.Built.Type("Void")]);
        var color = new EnumType("Color", "Probe", null, null, null) { UnderlyingType = h.Int };
        color.MembersList.Add(new EnumMember("Red", true, h.Literal(0L)));
        var type = shape switch
        {
            "optional" or "void-fill" => optional,
            "class-without-constructors" => HandBuiltModel.Class("Plain"),
            "enum-with-a-default-variant" => color,
            _ => h.Int,
        };
        var source = HandBuiltRefinements.Local(type, "source");
        Expression fill = shape == "void-fill" ? new VoidLiteralExpression(HandBuiltModel.Node(), VoidReading.Absence, type) : new DefaultExpression(HandBuiltModel.Node(), type);
        var declaration = new LocalDeclarationStatement(new LocalVariable("taken", type), new ReplaceExpression(HandBuiltModel.Node(), source, fill, type, isTake: true));

        Assert.Empty(h.Built.Analyze(new DefaultabilityAnalyzer(), HandBuiltModel.Block(declaration)));
    }

    [Fact]
    public void AReadonlyFieldIsReplacedDuringConstruction()
    {
        var fixedField = Field("Fixed", h.Int, new MemberModifiers { IsReadonly = true });
        var body = HandBuiltModel.Block(HandBuiltRefinements.Evaluate(
            new ReplaceExpression(HandBuiltModel.Node(), FieldOf(new ThisExpression(HandBuiltModel.Node(), owner), fixedField), h.Literal(2L), h.Int)));
        var constructor = new Constructor("Holder", owner, [], new MemberModifiers()) { Body = body, DeclaringType = owner };

        Assert.Empty(h.Built.Analyze(new ReadonlyAnalyzer(), body, owner: owner, member: constructor));
    }

    [Theory]
    [InlineData("static", "MIST0137")]
    [InlineData("locals", null)]
    public void APureMethodSwapsOnlyStorageItOwns(string shape, string? expected)
    {
        var clock = HandBuiltModel.Class("Clock");
        var ticks = Field("Ticks", h.Int, new MemberModifiers { IsStatic = true }, clock);
        var first = new LocalVariable("first", h.Int);
        var second = new LocalVariable("second", h.Int);
        Expression swapped = shape == "static"
            ? new MemberAccessExpression(HandBuiltModel.Node(37), new TypeReferenceExpression(HandBuiltModel.Node(), clock), ticks.Name, h.Int, member: new FieldResult(ticks, clock, []))
            : HandBuiltRefinements.Read(first);
        var body = HandBuiltModel.Block(
            new LocalDeclarationStatement(first, h.Literal(1L)),
            new LocalDeclarationStatement(second, h.Literal(2L)),
            HandBuiltRefinements.Evaluate(Swap(swapped, HandBuiltRefinements.Read(second))));
        var bump = new Method("Bump", h.Built.Type("Void"), [], new MemberModifiers { Accessibility = Accessibility.Public, IsPure = true, IsReadonly = true, IsStatic = true })
        {
            DeclaringType = clock,
            Body = body,
        };
        clock.MethodsList.Add(bump);

        var findings = h.Built.Analyze(new PurityAnalyzer(), body, owner: clock, member: bump);

        Assert.Equal(expected is null ? [] : [expected], findings.Select(finding => finding.Number.Value));
    }

    private static IProgramAnalyzer[] Judges => [new ExchangeAnalyzer(), new AssignabilityAnalyzer(), new PositionAnalyzer()];

    private IReadOnlyList<Mist.Common.Diagnostics.Diagnostic> Analyze(IProgramAnalyzer analyzer, Expression exchange)
    {
        return h.Built.Analyze(analyzer, HandBuiltModel.Block(HandBuiltRefinements.Evaluate(exchange)));
    }

    private SwapExpression Swap(Expression left, Expression right)
    {
        return new SwapExpression(HandBuiltModel.Node(), left, right, h.Built.Type("Void"));
    }

    private static ReplaceExpression Taken(Expression source)
    {
        return new ReplaceExpression(HandBuiltModel.Node(), source, new DefaultExpression(HandBuiltModel.Node(), source.Type), source.Type, isTake: true);
    }

    private Field Field(string name, IMistType type, MemberModifiers? modifiers = null, ClassType? declaring = null)
    {
        var holder = declaring ?? owner;
        var field = new Field(name, type, OwnershipKind.Unrestricted, modifiers ?? new MemberModifiers()) { DeclaringType = holder };
        holder.FieldsList.Add(field);
        return field;
    }

    private static MemberAccessExpression FieldOf(Expression receiver, Field field)
    {
        return new MemberAccessExpression(HandBuiltModel.Node(), receiver, field.Name, field.Type, member: new FieldResult(field, receiver.Type, []));
    }
}