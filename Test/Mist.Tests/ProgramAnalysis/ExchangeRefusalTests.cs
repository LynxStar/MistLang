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

        Block program(bool swapped)
        {
            var guarded = swapped
                ? HandBuiltRefinements.If(h.Binary(HandBuiltRefinements.Read(a.Local), BinaryOperatorKind.GreaterThan, h.Literal(0L)),
                    HandBuiltRefinements.Evaluate(new SwapExpression(HandBuiltModel.Node(), HandBuiltRefinements.Read(a.Local), HandBuiltRefinements.Read(b.Local), Void)),
                    HandBuiltRefinements.Need(HandBuiltRefinements.Read(a.Local), positive))
                : HandBuiltRefinements.If(h.Binary(HandBuiltRefinements.Read(a.Local), BinaryOperatorKind.GreaterThan, h.Literal(0L)),
                    HandBuiltRefinements.Need(HandBuiltRefinements.Read(a.Local), positive));
            return HandBuiltModel.Block(HandBuiltRefinements.Give(a, h.Literal(5L)), HandBuiltRefinements.Give(b, h.Literal(-1L)), guarded);
        }

        Assert.Empty(h.Built.Analyze(new RefinementAnalyzer(), program(swapped: false)));
        Assert.Equal("MIST0272", Assert.Single(h.Built.Analyze(new RefinementAnalyzer(), program(swapped: true))).Number.Value);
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