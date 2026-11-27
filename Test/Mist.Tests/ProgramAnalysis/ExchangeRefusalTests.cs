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
    public void AReadonlyLocalIsNotSwapped()
    {
        var fixedLocal = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("r", h.Int) { IsReadonly = true });

        Assert.Equal("MIST0207", Assert.Single(Analyze(new PositionAnalyzer(), Swap(fixedLocal, HandBuiltRefinements.Local(h.Int, "x")))).Number.Value);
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
    public void ASwapReadsBothOperandsButATakeOnlyWritesItsReceiver()
    {
        var unassigned = new LocalVariable("u", h.Int);
        var receiver = new LocalVariable("t", Optional);
        var swapped = HandBuiltModel.Block(
            new LocalDeclarationStatement(unassigned, null),
            HandBuiltRefinements.Give(HandBuiltRefinements.Local(h.Int, "x"), h.Literal(1L)),
            HandBuiltRefinements.Evaluate(new SwapExpression(HandBuiltModel.Node(), HandBuiltRefinements.Read(unassigned), HandBuiltRefinements.Local(h.Int, "x"), Void)));
        var taken = HandBuiltModel.Block(
            new LocalDeclarationStatement(receiver, null),
            Take(HandBuiltRefinements.Read(receiver), HandBuiltRefinements.Local(Optional, "source")));

        Assert.Equal("MIST0220", Assert.Single(h.Built.Analyze(new DefiniteAssignmentAnalyzer(), swapped)).Number.Value);
        Assert.Empty(h.Built.Analyze(new DefiniteAssignmentAnalyzer(), taken));
    }

    [Fact]
    public void ASwapForgetsWhatWasKnownOfEachOperand()
    {
        var a = HandBuiltRefinements.Local(h.Int, "a");
        var b = HandBuiltRefinements.Local(h.Int, "b");
        var positive = h.Refine(h.Int, ComparisonKind.GreaterThan, 0L);

        Block program(LocalReferenceExpression needed, bool swapped)
        {
            var known = h.And(
                h.Binary(HandBuiltRefinements.Read(a.Local), BinaryOperatorKind.GreaterThan, h.Literal(0L)),
                h.Binary(HandBuiltRefinements.Read(b.Local), BinaryOperatorKind.GreaterThan, h.Literal(0L)));
            var guarded = swapped
                ? HandBuiltRefinements.If(known,
                    HandBuiltRefinements.Evaluate(new SwapExpression(HandBuiltModel.Node(), HandBuiltRefinements.Read(a.Local), HandBuiltRefinements.Read(b.Local), Void)),
                    HandBuiltRefinements.Need(HandBuiltRefinements.Read(needed.Local), positive))
                : HandBuiltRefinements.If(known, HandBuiltRefinements.Need(HandBuiltRefinements.Read(needed.Local), positive));
            return HandBuiltModel.Block(HandBuiltRefinements.Give(a, h.Literal(5L)), HandBuiltRefinements.Give(b, h.Literal(7L)), guarded);
        }

        foreach(var needed in new[] { a, b })
        {
            Assert.Empty(h.Built.Analyze(new RefinementAnalyzer(), program(needed, swapped: false)));
            Assert.Equal("MIST0272", Assert.Single(h.Built.Analyze(new RefinementAnalyzer(), program(needed, swapped: true))).Number.Value);
        }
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
    public void AReplacedValueIsJudgedAgainstTheSlotAsAnAssignedOneIs()
    {
        var assigned = Analyze(new AssignabilityAnalyzer(), HandBuiltRefinements.Assign(HandBuiltRefinements.Local(h.Int, "a"), h.Literal("text")));
        var replaced = Analyze(new AssignabilityAnalyzer(), new ReplaceExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(h.Int, "a"), h.Literal("text"), h.Int));

        Assert.Equal(Assert.Single(assigned).Number.Value, Assert.Single(replaced).Number.Value);
    }

    [Fact]
    public void AReadonlyRefParameterIsNotSwappedAndAReadonlyLocalIsNotTakenFrom()
    {
        var parameter = new LocalVariable("p", h.Int)
        {
            IsRef = true,
            Parameter = new Parameter("p", h.Int, new ParameterModifier(true, true, OwnershipKind.Unrestricted, ByRefDirection.Ref)),
        };
        var fixedLocal = new LocalVariable("r", Optional) { IsReadonly = true };

        var swapped = Assert.Single(Analyze(new PositionAnalyzer(), Swap(HandBuiltRefinements.Read(parameter), HandBuiltRefinements.Local(h.Int, "x"))));
        var taken = Assert.Single(h.Built.Analyze(new PositionAnalyzer(), HandBuiltModel.Block(Take(HandBuiltRefinements.Local(Optional, "t"), HandBuiltRefinements.Read(fixedLocal)))));

        Assert.Equal("MIST0207", swapped.Number.Value);
        Assert.Equal("MIST0207", taken.Number.Value);
        Assert.Contains("taken from", taken.Message, StringComparison.Ordinal);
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
    [InlineData("enum-with-no-default-variant")]
    [InlineData("union-without-void")]
    [InlineData("tuple")]
    public void ATakeFromATypeTheEmitterCannotDefaultIsRefused(string shape)
    {
        var type = shape switch
        {
            "enum-with-no-default-variant" => Enum(defaultVariant: false),
            "union-without-void" => h.Built.Interner.GetOrCreateUnionType([h.Int, h.String]),
            _ => h.Built.Interner.GetOrCreateTupleType([h.Int, h.Int]),
        };
        var declaration = new LocalDeclarationStatement(new LocalVariable("t", type), Taken(HandBuiltRefinements.Local(type, "source")));

        Assert.Equal("MIST0518", Assert.Single(h.Built.Analyze(new DefaultabilityAnalyzer(), HandBuiltModel.Block(declaration))).Number.Value);
    }

    [Fact]
    public void ATakeThroughARefLocalIntoItsReferentIsRefused()
    {
        var a = new LocalVariable("a", Optional);
        var alias = new LocalVariable("alias", Optional) { IsRef = true };
        var body = HandBuiltModel.Block(
            new LocalDeclarationStatement(a, new DefaultExpression(HandBuiltModel.Node(), Optional)),
            new LocalDeclarationStatement(alias, HandBuiltRefinements.Read(a)),
            Take(HandBuiltRefinements.Read(alias), HandBuiltRefinements.Read(a)));

        Assert.Equal("MIST0519", Assert.Single(h.Built.Analyze(new ExchangeAnalyzer(), body)).Number.Value);
    }

    [Fact]
    public void ASwapOfARefinedParameterNamesTheRefinementItDiffersBy()
    {
        var swap = Swap(HandBuiltRefinements.Local(h.Refine(h.Int, ComparisonKind.GreaterThan, 0L, name: null), "x"), HandBuiltRefinements.Local(h.Int, "y"));

        Assert.Contains("'int where > 0' with a 'int'", Assert.Single(Analyze(new AssignabilityAnalyzer(), swap)).Message, StringComparison.Ordinal);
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