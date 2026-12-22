using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// An assignment through a property or an indexer that returns by reference (clr-ref-interop Requirements 4.2 and 6.4)
/// runs its getter and writes the storage the reference names, so every rule on writes judges it as it judges an
/// assignment through a call that returns by reference.
/// </summary>
[Trait("Tier", "2")]
public sealed class ReturnedReferenceWriteTests
{
    private static readonly MemberModifiers Public = new() { Accessibility = Accessibility.Public };
    private static readonly MemberModifiers Ref = Public with { IsRef = true };

    private readonly HandBuiltModel model = new();
    private readonly ClassType integer;
    private readonly ClassType cell = HandBuiltModel.Class("Cell");

    public ReturnedReferenceWriteTests()
    {
        integer = model.Type("Int32");
        integer.Modifiers = new MemberModifiers { IsReadonly = true, IsIntrinsic = true };
    }

    [Theory]
    [InlineData("property", "assigned")]
    [InlineData("property", "compounded")]
    [InlineData("property", "coalesced")]
    [InlineData("property-of-a-value", "assigned")]
    [InlineData("indexer", "assigned")]
    [InlineData("indexer", "compounded")]
    public void ItNeedsNoSetter(string member, string form)
    {
        Assert.Empty(model.Analyze(new AccessorAnalyzer(), Written(Target(member, Ref), form), owner: HandBuiltModel.Class("Probe")));
    }

    [Theory]
    [InlineData("property")]
    [InlineData("indexer")]
    public void AMistMemberThatIsBothReadonlyAndRefStillNeedsOne(string member)
    {
        var target = Target(member, Ref with { IsReadonly = true });

        var refused = Assert.Single(model.Analyze(new AccessorAnalyzer(), Written(target, "assigned"), owner: HandBuiltModel.Class("Probe")));

        Assert.Equal("MIST0215", refused.Number.Value);
    }

    [Theory]
    [InlineData("property")]
    [InlineData("indexer")]
    public void AReadonlyReferenceIsRefusedOnceAndAsOne(string member)
    {
        var target = Target(member, Ref with { ReturnsReadonlyRef = true, IsClrProjected = true });
        var body = Written(target, "assigned");

        var refused = Assert.Single(model.Analyze(new PositionAnalyzer(), body));

        Assert.Equal("MIST0208", refused.Number.Value);
        Assert.Empty(model.Analyze(new AccessorAnalyzer(), body, owner: HandBuiltModel.Class("Probe")));
    }

    [Theory]
    [InlineData("property")]
    [InlineData("indexer")]
    public void AGetterTheCallerCannotReachIsRefusedAsARead(string member)
    {
        var target = Target(member, Ref, new PropertyAccessor { Accessibility = Accessibility.Private });

        var refused = Assert.Single(model.Analyze(new AccessorAnalyzer(), Written(target, "assigned"), owner: HandBuiltModel.Class("Probe")));

        Assert.Equal("MIST0216", refused.Number.Value);
    }

    [Theory]
    [InlineData("property", true)]
    [InlineData("indexer", true)]
    [InlineData("property", false)]
    public void AReadonlyMethodMayNotWriteThroughIt(string member, bool isReadonly)
    {
        var body = Written(Target(member, Ref), "assigned");
        var method = new Method("Peek", integer, [], Public with { IsReadonly = isReadonly }) { DeclaringType = cell, Body = body };

        var findings = model.Analyze(new ReadonlyAnalyzer(), body, owner: cell, member: method);

        Assert.Equal(isReadonly ? ["MIST0261"] : [], findings.Select(finding => finding.Number.Value));
    }

    [Theory]
    [InlineData("property", "Slot")]
    [InlineData("indexer", "this[]")]
    public void APureMethodMayNotWriteThroughOneItDoesNotOwn(string member, string named)
    {
        var body = Written(Target(member, Ref with { IsPure = true, IsReadonly = false }), "assigned");
        var method = new Method("Quiet", integer, [], Public with { IsPure = true, IsReadonly = true }) { DeclaringType = cell, Body = body };

        var findings = model.Analyze(new PurityAnalyzer(), body, owner: cell, member: method);

        var refused = Assert.Single(findings, finding => finding.Number.Value == "MIST0137");
        Assert.StartsWith($"Cannot write through the reference '{named}' returns from pure method 'Quiet'", refused.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("property", true)]
    [InlineData("indexer", true)]
    [InlineData("a property with a setter", false)]
    public void AFactAboutAFieldItMayNameEndsThere(string member, bool refused)
    {
        var f = new FactHolderFragments();
        var getter = new PropertyAccessor { Body = HandBuiltModel.Block(new ReturnStatement(FactHolderFragments.Own(f.A), f.H.Int, isRef: true)) };
        Expression target = member == "indexer"
            ? new IndexExpression(HandBuiltModel.Node(), f.This, f.Number(0L), f.H.Int)
            {
                Indexer = new Indexer(f.H.Int, [new Parameter("i", f.H.Int)], Ref) { DeclaringType = f.Pair, Getter = getter },
            }
            : new PropertyReferenceExpression(HandBuiltModel.Node(), member == "property"
                ? new Property("Slot", f.H.Int, Ref) { DeclaringType = f.Pair, Getter = getter }
                : new Property("Slot", f.H.Int, Public) { DeclaringType = f.Pair, Getter = new PropertyAccessor { IsAuto = true }, Setter = new PropertyAccessor { IsAuto = true } });
        List<Statement> body = [FactHolderFragments.Set(FactHolderFragments.Own(f.A), f.Number(5L)),
            FactHolderFragments.Set(target, f.Number(1L)), f.Need(FactHolderFragments.Own(f.A, FactHolderFlowTests.Last))];

        FactHolderFlowTests.AssertRefusedOnlyAfter(f, body, refused);
    }

    [Theory]
    [InlineData("property", true)]
    [InlineData("indexer", true)]
    [InlineData("a property with a setter", false)]
    public void ItsGetterRunsBeforeTheAssignedValue(string member, bool evaluated)
    {
        var target = member == "a property with a setter" ? Target("property", Public) : Target(member, Ref);
        var graph = FlowGraphBuilder.Build(Written(target, "assigned"));

        var steps = graph.Blocks.SelectMany(block => block.Steps).ToList();
        var getter = steps.FindIndex(step => step.Kind == FlowStepKind.Evaluate && ReferenceEquals(step.Node, target));
        var value = steps.FindIndex(step => step.Kind == FlowStepKind.Evaluate && step.Node is LiteralExpression { Value: 1L });

        Assert.Equal(evaluated, getter >= 0);
        Assert.True(getter < value);
    }

    private Expression Target(string member, MemberModifiers modifiers, PropertyAccessor? getter = null)
    {
        getter ??= new PropertyAccessor();
        var self = new ThisExpression(HandBuiltModel.Node(), cell);
        if(member == "indexer")
        {
            var indexer = new Indexer(integer, [new Parameter("i", integer)], modifiers) { DeclaringType = cell, Getter = getter };
            return new IndexExpression(HandBuiltModel.Node(), self, HandBuiltModel.Literal(integer, 0L), integer) { Indexer = indexer };
        }

        var property = new Property("Slot", integer, modifiers) { DeclaringType = cell, Getter = getter };
        return member == "property"
            ? new PropertyReferenceExpression(HandBuiltModel.Node(), property)
            : new MemberAccessExpression(HandBuiltModel.Node(), self, property.Name, integer, member: new PropertyResult(property, cell, []));
    }

    private Block Written(Expression target, string form)
    {
        var one = HandBuiltModel.Literal(integer, 1L);
        Expression write = form == "compounded"
            ? new CompoundAssignmentExpression(HandBuiltModel.Node(), target, BinaryOperatorKind.Add, one, integer, null, IncrementForm.None)
            : new AssignmentExpression(HandBuiltModel.Node(), target, one, integer, form == "coalesced");
        return HandBuiltModel.Block(new ExpressionStatement(write));
    }
}