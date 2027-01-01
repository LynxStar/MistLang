using Mist.ProgramAnalysis.Rules;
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

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class ExchangeRefusalTests
{
    private readonly HandBuiltRefinements h = new();
    private readonly ClassType owner = HandBuiltModel.Class("Holder");

    [Fact]
    public void APropertyOperandIsRefused()
    {
        var property = new Property("Count", h.Int, new MemberModifiers()) { DeclaringType = owner };
        var holder = HandBuiltRefinements.Local(owner, "holder");
        var swap = Swap(new MemberAccessExpression(HandBuiltModel.Node(), holder, "Count", h.Int, member: new PropertyResult(property, owner, [])), HandBuiltRefinements.Local(h.Int, "a"));

        Assert.Equal("MIST0516", Assert.Single(Analyze(new ExchangeAnalyzer(), swap)).Number.Value);
    }

    [Fact]
    public void ATakeFromItselfIsRefusedAndADistinctOneIsNot()
    {
        var a = new LocalVariable("a", Optional);
        var b = new LocalVariable("b", Optional);

        Assert.Equal("MIST0519", Assert.Single(h.Built.Analyze(new ExchangeAnalyzer(), HandBuiltModel.Block(Take(HandBuiltRefinements.Read(a), HandBuiltRefinements.Read(a))))).Number.Value);
        Assert.Empty(h.Built.Analyze(new ExchangeAnalyzer(), HandBuiltModel.Block(Take(HandBuiltRefinements.Read(a), HandBuiltRefinements.Read(b)))));
    }

    [Theory]
    [InlineData("original", true)]
    [InlineData("rebound", false)]
    [InlineData("both", true)]
    [InlineData("one", false)]
    public void TakeRequiresDistinctStorageAtTheJoin(string binding, bool refused)
    {
        var first = new LocalVariable("first", h.Int);
        var other = new LocalVariable("other", h.Int);
        var alias = new LocalVariable("alias", h.Int) { IsRef = true };
        var declaration = new LocalDeclarationStatement(alias, HandBuiltRefinements.Read(binding == "both" ? other : first));
        RefRebindStatement bind(LocalVariable local)
        {
            return new RefRebindStatement(HandBuiltModel.Node(), HandBuiltRefinements.Read(alias), HandBuiltRefinements.Read(local));
        }

        Statement change = binding switch
        {
            "original" => HandBuiltModel.Block(),
            "rebound" => bind(other),
            _ => new IfStatement(HandBuiltRefinements.Local(h.Bool), HandBuiltModel.Block(bind(first)),
                HandBuiltModel.Block(bind(binding == "both" ? first : other))),
        };
        var body = HandBuiltModel.Block(declaration, change, Take(HandBuiltRefinements.Read(first), HandBuiltRefinements.Read(alias)));
        var findings = h.Built.Analyze(new ExchangeAnalyzer(), body);

        Assert.Equal(refused ? ["MIST0519"] : Array.Empty<string>(), findings.Select(finding => finding.Number.Value));
    }

    [Fact]
    public void SwappedOperandsOfDifferentTypesAreRefused()
    {
        var swap = Swap(HandBuiltRefinements.Local(h.Int, "a"), HandBuiltRefinements.Local(h.Built.Type("Int64"), "b"));

        Assert.Equal("MIST0517", Assert.Single(Analyze(new AssignabilityAnalyzer(), swap)).Number.Value);
    }

    [Fact]
    public void ATakeDeclarationMustDeclareItsSourcesType()
    {
        var source = HandBuiltRefinements.Local(h.Int, "plain");
        var declaration = new LocalDeclarationStatement(new LocalVariable("widened", h.Built.Type("Int64")), Taken(source));

        Assert.Equal("MIST0520", Assert.Single(h.Built.Analyze(new AssignabilityAnalyzer(), HandBuiltModel.Block(declaration))).Number.Value);
    }

    [Fact]
    public void AReadonlyFieldIsNotWrittenByAnExchangeOutsideConstruction()
    {
        var fixedField = new Field("Fixed", h.Int, OwnershipKind.Unrestricted, new MemberModifiers { IsReadonly = true }) { DeclaringType = owner };
        var self = new ThisExpression(HandBuiltModel.Node(), owner);
        var replace = new ReplaceExpression(HandBuiltModel.Node(), FieldOf(self, fixedField), h.Literal(2L), h.Int);
        var body = HandBuiltModel.Block(HandBuiltRefinements.Evaluate(replace));
        var method = new Method("Bump", h.Int, [], new MemberModifiers()) { Body = body, DeclaringType = owner };

        Assert.Equal("MIST0262", Assert.Single(h.Built.Analyze(new ReadonlyAnalyzer(), body, owner: owner, member: method)).Number.Value);
    }

    [Fact]
    public void AReadonlyMethodIsRefusedAnExchangeOfItsInstanceAsItIsAnAssignment()
    {
        var plain = new Field("Plain", h.Int, OwnershipKind.Unrestricted, new MemberModifiers()) { DeclaringType = owner };
        IReadOnlyList<Mist.Common.Diagnostics.Diagnostic> judged(Expression write)
        {
            var body = HandBuiltModel.Block(HandBuiltRefinements.Evaluate(write));
            var method = new Method("Peek", h.Int, [], new MemberModifiers { IsReadonly = true }) { Body = body, DeclaringType = owner };
            return h.Built.Analyze(new ReadonlyAnalyzer(), body, owner: owner, member: method);
        }

        var assigned = judged(HandBuiltRefinements.Assign(FieldOf(new ThisExpression(HandBuiltModel.Node(), owner), plain), h.Literal(1L)));
        var swapped = judged(Swap(FieldOf(new ThisExpression(HandBuiltModel.Node(), owner), plain), HandBuiltRefinements.Local(h.Int, "x")));

        Assert.Equal(Assert.Single(assigned).Number.Value, Assert.Single(swapped).Number.Value);
    }

    [Fact]
    public void ATakeFromARefinementThatRefusesZeroIsRefused()
    {
        var count = HandBuiltRefinements.Local(h.Refine(h.Int, ComparisonKind.GreaterThan, 0L), "count");
        var declaration = new LocalDeclarationStatement(new LocalVariable("taken", count.Type), Taken(count));

        Assert.Equal("MIST0518", Assert.Single(h.Built.Analyze(new DefaultabilityAnalyzer(), HandBuiltModel.Block(declaration))).Number.Value);
    }

    [Fact]
    public void ATakeIntoAPropertyAndAReplaceOfOneAreRefused()
    {
        var property = new Property("Count", h.Int, new MemberModifiers()) { DeclaringType = owner };
        MemberAccessExpression count()
        {
            return new(HandBuiltModel.Node(), HandBuiltRefinements.Local(owner, "holder"), "Count", h.Int, member: new PropertyResult(property, owner, []));
        }

        var replace = new ReplaceExpression(HandBuiltModel.Node(), count(), h.Literal(1L), h.Int);

        Assert.Equal("MIST0516", Assert.Single(Analyze(new ExchangeAnalyzer(), replace)).Number.Value);
        Assert.Equal("MIST0516", Assert.Single(h.Built.Analyze(new ExchangeAnalyzer(), HandBuiltModel.Block(Take(count(), HandBuiltRefinements.Local(h.Int, "a"))))).Number.Value);
    }

    [Fact]
    public void AnAutomaticPropertyIsReplacedButNeitherTakenFromNorSwapped()
    {
        var property = new Property("Count", h.Int, default)
        {
            DeclaringType = owner,
            Getter = new PropertyAccessor { IsAuto = true },
            Setter = new PropertyAccessor { IsAuto = true },
        };
        MemberAccessExpression count()
        {
            return new(HandBuiltModel.Node(), HandBuiltRefinements.Local(owner, "holder"), "Count", h.Int, member: new PropertyResult(property, owner, []));
        }

        var other = HandBuiltRefinements.Local(h.Int, "a");

        Assert.Empty(Analyze(new ExchangeAnalyzer(), new ReplaceExpression(HandBuiltModel.Node(), count(), h.Literal(1L), h.Int)));
        Assert.Equal("MIST0157", Assert.Single(Analyze(new AssignabilityAnalyzer(), new ReplaceExpression(HandBuiltModel.Node(), count(), h.Literal("text"), h.Int))).Number.Value);
        Assert.Equal("MIST0516", Assert.Single(Analyze(new ExchangeAnalyzer(), Swap(count(), other))).Number.Value);
        Assert.Equal("MIST0516", Assert.Single(h.Built.Analyze(new ExchangeAnalyzer(), HandBuiltModel.Block(Take(other, count())))).Number.Value);
    }

    [Fact]
    public void AReplacedValueIsJudgedAgainstTheSlotAsAnAssignedOneIs()
    {
        var assigned = Analyze(new AssignabilityAnalyzer(), HandBuiltRefinements.Assign(HandBuiltRefinements.Local(h.Int, "a"), h.Literal("text")));
        var replaced = Analyze(new AssignabilityAnalyzer(), new ReplaceExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(h.Int, "a"), h.Literal("text"), h.Int));

        Assert.Equal(Assert.Single(assigned).Number.Value, Assert.Single(replaced).Number.Value);
    }

    [Fact]
    public void AReadonlyRefParameterIsNotSwapped()
    {
        var parameter = new LocalVariable("p", h.Int)
        {
            IsRef = true,
            Parameter = new Parameter("p", h.Int, new ParameterModifier(true, true, OwnershipKind.Unrestricted, ByRefDirection.Ref)),
        };

        var swapped = Assert.Single(Analyze(new PositionAnalyzer(), Swap(HandBuiltRefinements.Read(parameter), HandBuiltRefinements.Local(h.Int, "x"))));

        Assert.Equal("MIST0207", swapped.Number.Value);
    }

    [Fact]
    public void ATakeFromAClassWithNoDefaultIsATakeRefusalWhereAWrittenDefaultIsNot()
    {
        var locked = HandBuiltModel.Class("Locked");
        locked.ConstructorsList.Add(new Constructor("Locked", locked, [new Parameter("seed", h.Int)], new MemberModifiers()) { DeclaringType = locked });
        var source = HandBuiltRefinements.Local(locked, "source");

        var taken = h.Built.Analyze(new DefaultabilityAnalyzer(), HandBuiltModel.Block(new LocalDeclarationStatement(new LocalVariable("t", locked), Taken(source))));
        var written = h.Built.Analyze(new DefaultabilityAnalyzer(), HandBuiltModel.Block(new LocalDeclarationStatement(new LocalVariable("d", locked), new DefaultExpression(HandBuiltModel.Node(), locked))));

        Assert.Equal("MIST0518", Assert.Single(taken).Number.Value);
        Assert.Equal("MIST0180", Assert.Single(written).Number.Value);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ATakeFromFlagsWithoutAZeroMemberUsesTheEmptySet(bool packed)
    {
        var type = Enum(defaultVariant: false);
        type.IsFlags = true;
        type.Packing = packed ? new PackedRegion(HandBuiltModel.Node(), true, null, null) : null;
        var declaration = new LocalDeclarationStatement(new LocalVariable("t", type), Taken(HandBuiltRefinements.Local(type, "source")));

        Assert.Empty(h.Built.Analyze(new DefaultabilityAnalyzer(), HandBuiltModel.Block(declaration)));
    }

    [Theory]
    [InlineData("enum-with-no-default-variant")]
    [InlineData("union-without-void")]
    [InlineData("tuple-holding-an-enum-with-no-default-variant")]
    [InlineData("tuple-holding-a-refinement-without-its-zero")]
    public void ATakeFromATypeTheEmitterCannotDefaultIsRefused(string shape)
    {
        var type = shape switch
        {
            "enum-with-no-default-variant" => Enum(defaultVariant: false),
            "union-without-void" => h.Built.Interner.GetOrCreateUnionType([h.Int, h.String]),
            "tuple-holding-an-enum-with-no-default-variant" => h.Built.Interner.GetOrCreateTupleType([h.Int, Enum(defaultVariant: false)]),
            _ => h.Built.Interner.GetOrCreateTupleType([h.Refine(h.Int, ComparisonKind.GreaterThan, 0L), h.Int]),
        };
        var declaration = new LocalDeclarationStatement(new LocalVariable("t", type), Taken(HandBuiltRefinements.Local(type, "source")));

        Assert.Equal("MIST0518", Assert.Single(h.Built.Analyze(new DefaultabilityAnalyzer(), HandBuiltModel.Block(declaration))).Number.Value);
    }

    [Fact]
    public void ASwapAcrossARefinementAndItsBaseNamesTheRefinement()
    {
        var swap = Swap(HandBuiltRefinements.Local(h.Refine(h.Int, ComparisonKind.GreaterThan, 0L, name: null), "x"), HandBuiltRefinements.Local(h.Int, "y"));

        Assert.Contains("'int where > 0' with a 'int'", Assert.Single(Analyze(new AssignabilityAnalyzer(), swap)).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ATakeOfAnOwnedValueIntoAFieldOfItsOwnSourceIsRefused()
    {
        var node = OwnedSlotFragments.Class("Node", new MemberModifiers { IsOwned = true });
        var optional = h.Built.Interner.GetOrCreateUnionType([node, Void]);
        var next = OwnedSlotFragments.Hold(node, "Next", optional);
        var cur = new LocalVariable("cur", optional);
        var take = Take(OwnedSlotFragments.Access(OwnedSlotFragments.Ref(cur), next), OwnedSlotFragments.Ref(cur));

        var finding = Assert.Single(h.Built.Analyze(new ExchangeAnalyzer(), HandBuiltModel.Block(take), types: [node]));

        Assert.Equal("MIST0613", finding.Number.Value);
        Assert.StartsWith("Cannot take 'cur' into 'cur.Next': 'cur.Next' is reached through 'cur'", finding.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("reached-through", "'cur' and 'cur.Next'")]
    [InlineData("holder-on-the-right", "'cur.Next' and 'cur'")]
    [InlineData("same-location", "'cur' and 'cur'")]
    public void ASwapOfAnOwnedValueWithItselfOrWithWhatItHoldsIsRefused(string shape, string named)
    {
        var node = OwnedSlotFragments.Class("Node", new MemberModifiers { IsOwned = true });
        var next = OwnedSlotFragments.Hold(node, "Next", node);
        var cur = new LocalVariable("cur", node);
        Expression field = OwnedSlotFragments.Access(OwnedSlotFragments.Ref(cur), next);
        var swap = shape switch
        {
            "reached-through" => Swap(OwnedSlotFragments.Ref(cur), field),
            "holder-on-the-right" => Swap(field, OwnedSlotFragments.Ref(cur)),
            _ => Swap(OwnedSlotFragments.Ref(cur), OwnedSlotFragments.Ref(cur)),
        };

        var finding = Assert.Single(h.Built.Analyze(new ExchangeAnalyzer(), HandBuiltModel.Block(HandBuiltRefinements.Evaluate(swap)), types: [node]));

        Assert.Equal("MIST0583", finding.Number.Value);
        Assert.Contains(named, finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ATakeIntoACallResultIsRefusedOnceByTheExchangeRule()
    {
        var method = new Method("Make", Optional, [], new MemberModifiers());
        var call = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), method), [], Optional, method, []);

        var finding = Assert.Single(Together(HandBuiltModel.Block(Take(call, HandBuiltRefinements.Local(Optional, "source"))), new PositionAnalyzer(), new ExchangeAnalyzer()));

        Assert.Equal("MIST0516", finding.Number.Value);
    }

    [Fact]
    public void AGetOnlyPropertySwappedIsRefusedOnceByTheExchangeRule()
    {
        var property = new Property("Count", h.Int, new MemberModifiers()) { DeclaringType = owner, Getter = new PropertyAccessor() };
        var access = new MemberAccessExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(owner, "holder"), "Count", h.Int, member: new PropertyResult(property, owner, []));

        var finding = Assert.Single(Together(HandBuiltModel.Block(HandBuiltRefinements.Evaluate(Swap(access, HandBuiltRefinements.Local(h.Int, "a")))), new ExchangeAnalyzer(), new AccessorAnalyzer()));

        Assert.Equal("MIST0516", finding.Number.Value);
    }

    [Fact]
    public void ATakeFromAnUnknownSourceIsRefusedOnlyAsAnUnknownDefault()
    {
        var unknown = UnknownType.Instance;
        var declaration = new LocalDeclarationStatement(new LocalVariable("t", unknown), Taken(HandBuiltRefinements.Local(unknown, "source")));

        var finding = Assert.Single(Together(HandBuiltModel.Block(declaration), new UnknownClosureAnalyzer(), new DefaultabilityAnalyzer()));

        Assert.Equal("MIST0204", finding.Number.Value);
    }

    [Theory]
    [InlineData("swap", "MIST0517")]
    [InlineData("take-declaration", "MIST0520")]
    public void AnExchangeAcrossARefinementAndItsBaseIsRefusedOnceAsATypeMismatch(string shape, string expected)
    {
        var refined = h.Refine(h.Int, ComparisonKind.GreaterThan, 0L);
        var positive = HandBuiltRefinements.Local(refined, "positive");
        var plain = HandBuiltRefinements.Local(h.Int, "plain");
        Statement exchange = shape == "swap"
            ? HandBuiltRefinements.Evaluate(Swap(HandBuiltRefinements.Read(positive.Local), HandBuiltRefinements.Read(plain.Local)))
            : new LocalDeclarationStatement(new LocalVariable("taken", refined), Taken(HandBuiltRefinements.Read(plain.Local)));
        var body = HandBuiltModel.Block(HandBuiltRefinements.Give(positive, h.Literal(5L)), HandBuiltRefinements.Give(plain, h.Literal(0L)), exchange);

        var finding = Assert.Single(Together(body, new AssignabilityAnalyzer(), new RefinementAnalyzer()));

        Assert.Equal(expected, finding.Number.Value);
    }

    [Fact]
    public void ATakeFromANonLocationIsRefusedAsATakeFromAndNothingElse()
    {
        var property = new Property("Count", Optional, new MemberModifiers()) { DeclaringType = owner };
        var source = new MemberAccessExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(owner, "holder"), "Count", Optional, member: new PropertyResult(property, owner, []));
        var a = new LocalVariable("a", Optional);

        var finding = Assert.Single(h.Built.Analyze(new ExchangeAnalyzer(), HandBuiltModel.Block(Take(HandBuiltRefinements.Read(a), source))));

        Assert.Equal("MIST0516", finding.Number.Value);
        Assert.StartsWith("Cannot take from property 'Count'", finding.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("swap")]
    [InlineData("take-declaration")]
    [InlineData("replace")]
    public void AssignabilityLeavesAnOperandThatIsNoLocationToTheExchangeRule(string shape)
    {
        var property = new Property("Count", h.Int, new MemberModifiers()) { DeclaringType = owner };
        var count = new MemberAccessExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(owner, "holder"), "Count", h.Int, member: new PropertyResult(property, owner, []));
        Statement exchange = shape switch
        {
            "swap" => HandBuiltRefinements.Evaluate(Swap(count, HandBuiltRefinements.Local(h.Built.Type("Int64"), "wide"))),
            "take-declaration" => new LocalDeclarationStatement(new LocalVariable("wide", h.Built.Type("Int64")), Taken(count)),
            _ => HandBuiltRefinements.Evaluate(new ReplaceExpression(HandBuiltModel.Node(), count, h.Literal("text"), h.Int)),
        };

        Assert.Empty(h.Built.Analyze(new AssignabilityAnalyzer(), HandBuiltModel.Block(exchange)));
    }

    [Fact]
    public void AReadonlyLocalIsNotSwapped()
    {
        var fixedLocal = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("r", h.Int) { IsReadonly = true });

        Assert.Equal("MIST0207", Assert.Single(Analyze(new PositionAnalyzer(), Swap(fixedLocal, HandBuiltRefinements.Local(h.Int, "x")))).Number.Value);
    }

    [Fact]
    public void ASwapReadsBothOperandsButATakeOnlyWritesItsReceiver()
    {
        var optional = new UnionType([owner, Void]);
        var unassigned = new LocalVariable("u", h.Int);
        var receiver = new LocalVariable("t", optional);
        var swapped = HandBuiltModel.Block(
            new LocalDeclarationStatement(unassigned, null),
            HandBuiltRefinements.Give(HandBuiltRefinements.Local(h.Int, "x"), h.Literal(1L)),
            HandBuiltRefinements.Evaluate(new SwapExpression(HandBuiltModel.Node(), HandBuiltRefinements.Read(unassigned), HandBuiltRefinements.Local(h.Int, "x"), Void)));
        var taken = HandBuiltModel.Block(
            new LocalDeclarationStatement(receiver, null),
            Take(HandBuiltRefinements.Read(receiver), HandBuiltRefinements.Local(optional, "source")));

        Assert.Equal("MIST0220", Assert.Single(h.Built.Analyze(new DefiniteAssignmentAnalyzer(), swapped)).Number.Value);
        Assert.Empty(h.Built.Analyze(new DefiniteAssignmentAnalyzer(), taken));
    }

    [Fact]
    public void AReplacedValueMustSatisfyTheSlotsRefinement()
    {
        var count = HandBuiltRefinements.Local(h.Refine(h.Int, ComparisonKind.GreaterThan, 0L), "count");
        var body = HandBuiltModel.Block(
            HandBuiltRefinements.Give(count, h.Literal(3L)),
            HandBuiltRefinements.Evaluate(new ReplaceExpression(HandBuiltModel.Node(), HandBuiltRefinements.Read(count.Local), h.Literal(0L), count.Type)));

        Assert.Equal("MIST0271", Assert.Single(h.Built.Analyze(new RefinementAnalyzer(), body)).Number.Value);
    }

    [Fact]
    public void AReadonlyLocalIsNotTakenFrom()
    {
        var optional = new UnionType([owner, Void]);
        var fixedLocal = new LocalVariable("r", optional) { IsReadonly = true };

        var taken = Assert.Single(h.Built.Analyze(new PositionAnalyzer(), HandBuiltModel.Block(Take(HandBuiltRefinements.Local(optional, "t"), HandBuiltRefinements.Read(fixedLocal)))));

        Assert.Equal("MIST0207", taken.Number.Value);
        Assert.Contains("taken from", taken.Message, StringComparison.Ordinal);
    }

    private EnumType Enum(bool defaultVariant)
    {
        var type = new EnumType("Color", "Probe", null, null, null) { UnderlyingType = h.Int };
        type.MembersList.Add(new EnumMember("Red", defaultVariant, h.Literal(0L)));
        type.MembersList.Add(new EnumMember("Green", false, h.Literal(1L)));
        return type;
    }

    private IMistType Void => h.Built.Type("Void");

    private IMistType Optional => h.Built.Interner.GetOrCreateUnionType([owner, Void]);

    private IReadOnlyList<Mist.Common.Diagnostics.Diagnostic> Together(Block body, params Mist.ProgramAnalysis.IProgramAnalyzer[] analyzers)
    {
        var diagnostics = new Mist.Common.Diagnostics.DiagnosticBag();
        var failures = new Mist.ProgramAnalysis.ExpressionFailures();
        foreach(var analyzer in analyzers)
        {
            analyzer.Analyze(h.Built.Context(analyzer, diagnostics, body, owner: owner, failures: failures));
        }

        return diagnostics.ToImmutableArray();
    }

    private IReadOnlyList<Mist.Common.Diagnostics.Diagnostic> Analyze(Mist.ProgramAnalysis.IProgramAnalyzer analyzer, Expression exchange)
    {
        return h.Built.Analyze(analyzer, HandBuiltModel.Block(HandBuiltRefinements.Evaluate(exchange)));
    }

    private SwapExpression Swap(Expression left, Expression right)
    {
        return new SwapExpression(HandBuiltModel.Node(), left, right, Void);
    }

    private static ReplaceExpression Taken(Expression source)
    {
        return new ReplaceExpression(HandBuiltModel.Node(), source, new DefaultExpression(HandBuiltModel.Node(), source.Type), source.Type, isTake: true);
    }

    private static ExpressionStatement Take(Expression target, Expression source)
    {
        return HandBuiltRefinements.Evaluate(HandBuiltRefinements.Assign(target, Taken(source)));
    }

    private MemberAccessExpression FieldOf(Expression receiver, Field field)
    {
        return new MemberAccessExpression(HandBuiltModel.Node(), receiver, field.Name, field.Type, member: new FieldResult(field, owner, []));
    }
}