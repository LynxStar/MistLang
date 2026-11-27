using Mist.Generated;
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
public sealed class StructCopyFlowTests
{
    [Theory]
    [InlineData("binding")]
    [InlineData("parameter")]
    [InlineData("field")]
    public void MovingAnOwnedStructInvalidatesItsSource(string destination)
    {
        var (type, clones) = StructCopyDecisionTests.Mixed("mixed");
        var model = new HandBuiltModel();
        model.Model.Clones = clones;
        var source = new LocalVariable("m", type) { Ownership = OwnershipKind.Owned, WrittenOwnership = OwnershipKind.Owned };
        var value = new LocalReferenceExpression(HandBuiltModel.Node(20), source);
        Statement move = destination switch
        {
            "parameter" => new ExpressionStatement(Call(type, OwnershipKind.Owned, value)),
            "field" => new ExpressionStatement(new AssignmentExpression(HandBuiltModel.Node(),
                new FieldReferenceExpression(HandBuiltModel.Node(), new Field("Held", type, OwnershipKind.Owned, default) { DeclaringType = HandBuiltModel.OwnedClass("Holder") }), value, type)),
            _ => new LocalDeclarationStatement(new LocalVariable("q", type) { Ownership = OwnershipKind.Owned }, value),
        };
        var body = HandBuiltModel.Block(
            new LocalDeclarationStatement(source, new NewExpression(HandBuiltModel.Node(), type, [], null, [], [])), move,
            new ExpressionStatement(Call(type, OwnershipKind.Frozen, new LocalReferenceExpression(HandBuiltModel.Node(40), source))));

        var diagnostic = Assert.Single(model.Analyze(new OwnershipAnalyzer(), body));

        Assert.Equal("MIST0227", diagnostic.Number.Value);
        Assert.Equal(41, diagnostic.Position().Start.Column);
        Assert.Contains("m", diagnostic.Message);
    }

    [Theory]
    [InlineData("mixed")]
    [InlineData("nested")]
    public void ACopyOfALeaseIntoAnOwnedPlaceLeavesTheLeaseUsable(string shape)
    {
        var (type, clones) = StructCopyDecisionTests.Mixed(shape);
        var model = new HandBuiltModel();
        model.Model.Clones = clones;
        var lease = new LocalVariable("m", type) { Ownership = OwnershipKind.Frozen };
        var source = new LocalReferenceExpression(HandBuiltModel.Node(20), lease);
        var body = HandBuiltModel.Block(
            new LocalDeclarationStatement(new LocalVariable("q", type) { Ownership = OwnershipKind.Owned }, new CloneExpression(source.Node, source, copiesOwnedFields: true)),
            new ExpressionStatement(Call(type, OwnershipKind.Frozen, new LocalReferenceExpression(HandBuiltModel.Node(40), lease))));

        Assert.Empty(model.Analyze(new OwnershipAnalyzer(), body));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void AFrozenLeaseOfAnOwnedStructLeavesTheOwnedSourceUsable(bool assignment, bool throughField)
    {
        var (type, clones) = StructCopyDecisionTests.Mixed("mixed");
        var model = new HandBuiltModel();
        model.Model.Clones = clones;
        var holder = HandBuiltModel.Class("Holder");
        holder.Modifiers = holder.Modifiers with { IsOwned = true };
        var field = new Field("Held", type, OwnershipKind.Unrestricted, default) { DeclaringType = holder };
        holder.FieldsList.Add(field);
        var source = new LocalVariable("m", throughField ? holder : type) { Ownership = OwnershipKind.Owned };
        Expression read(int offset)
        {
            var local = new LocalReferenceExpression(HandBuiltModel.Node(offset), source);
            return throughField
                ? new MemberAccessExpression(HandBuiltModel.Node(offset), local, field.Name, type, member: new FieldResult(field, holder, []))
                : local;
        }

        var destination = new LocalVariable("q", type) { Ownership = OwnershipKind.Frozen };
        var value = read(0);
        Statement[] copy = assignment
            ?
            [
                new LocalDeclarationStatement(destination, new NewExpression(HandBuiltModel.Node(), type, [], null, [], [])),
                new ExpressionStatement(new AssignmentExpression(HandBuiltModel.Node(), new LocalReferenceExpression(HandBuiltModel.Node(), destination), value, type)),
            ]
            : [new LocalDeclarationStatement(destination, value)];
        var body = HandBuiltModel.Block(
            [
                new LocalDeclarationStatement(source, new NewExpression(HandBuiltModel.Node(), source.Type, [], null, [], [])),
                .. copy,
                new ExpressionStatement(Call(type, OwnershipKind.Frozen, read(40))),
            ]);

        Assert.Empty(model.Analyze(new OwnershipAnalyzer(), body));
    }

    [Fact]
    public void AnOwnedCopyOfAStructFieldDoesNotLendItsHolder()
    {
        var (type, clones) = StructCopyDecisionTests.Mixed("mixed");
        var model = new HandBuiltModel();
        model.Model.Clones = clones;
        var holder = HandBuiltModel.Class("Holder");
        holder.Modifiers = holder.Modifiers with { IsOwned = true };
        var field = new Field("Held", type, OwnershipKind.Owned, default) { DeclaringType = holder };
        holder.FieldsList.Add(field);
        var source = new LocalVariable("h", holder) { Ownership = OwnershipKind.Owned };
        var read = new MemberAccessExpression(HandBuiltModel.Node(), new LocalReferenceExpression(HandBuiltModel.Node(), source), field.Name, type,
            member: new FieldResult(field, holder, []));
        var body = HandBuiltModel.Block(
            new LocalDeclarationStatement(source, new NewExpression(HandBuiltModel.Node(), holder, [], null, [], [])),
            new LocalDeclarationStatement(new LocalVariable("copy", type) { Ownership = OwnershipKind.Owned }, new CloneExpression(read.Node, read, copiesOwnedFields: true)),
            new LocalDeclarationStatement(new LocalVariable("other", holder) { Ownership = OwnershipKind.Owned }, new LocalReferenceExpression(HandBuiltModel.Node(40), source)));

        Assert.Empty(model.Analyze(new OwnershipAnalyzer(), body));
    }

    [Fact]
    public void ACopyIntoAnOwnedPlaceThatCannotCloneASlotNamesTheSlotsTypeAndRemedy()
    {
        var (type, clones) = StructCopyDecisionTests.Unclonable();
        var model = new HandBuiltModel();
        model.Model.Clones = clones;
        var source = new LocalReferenceExpression(HandBuiltModel.Node(40), new LocalVariable("m", type) { Ownership = OwnershipKind.Frozen });
        var copy = new CloneExpression(source.Node, source, copiesOwnedFields: true);
        var body = HandBuiltModel.Block(new LocalDeclarationStatement(new LocalVariable("q", type) { Ownership = OwnershipKind.Owned }, copy));

        var diagnostic = Assert.Single(model.Analyze(new OwnershipAnalyzer(), body));

        Assert.Equal("MIST0506", diagnostic.Number.Value);
        Assert.Equal(41, diagnostic.Position().Start.Column);
        Assert.Equal(
            "Cannot clone this 'Slot<T>': 'Slot<T>' cannot be cloned: field 'V' of 'Slot' is owned but holds 'T', which cannot be cloned (type parameter 'T' is not constrained to 'IClonable<T>'); give that field's type a 'Clone()' of its own or move from an owned source.",
            diagnostic.Message);
    }

    private static InvocationExpression Call(IMistType type, OwnershipKind ownership, Expression value)
    {
        var method = new Method("Take", new StructType("Void", "Standard", new Scope(null), null, null),
            [new Parameter("value", type, new ParameterModifier(false, false, ownership)) { DeclarationNode = DeclarationFragments.At<ParameterNode>(0) }], new MemberModifiers { IsStatic = true });
        return new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), method), [value], method.ReturnType, method, [type]);
    }
}