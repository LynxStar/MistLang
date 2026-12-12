using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.RuntimeDependentValues;

[Trait("Tier", "2")]
public sealed class WrittenMemberClosingFlowTests
{
    private readonly HandBuiltSlots slots = new();

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void ARefusedMemberSlotDoesNotAlsoOweAnAssignmentFit(bool property, bool qualified)
    {
        var owner = HandBuiltModel.Class("Holder<>");
        var length = Slot(owner, "N", slots.Int);
        var ring = HandBuiltSlots.Generic(HandBuiltModel.Class("Ring<>"), "K", slots.ZeroOrPositive);
        var reached = qualified ? slots.Dependent("M") : length;
        var receiver = qualified ? HandBuiltRefinements.Local(slots.Closed(owner, reached), "holder") : null;
        var target = Member(owner, ring, [length], [reached], property, receiver);

        var findings = Assign(owner, target, slots.Closed(ring, slots.Literal(3)));

        Assert.Equal("MIST0279", Assert.Single(findings).Number.Value);
    }

    [Fact]
    public void ARefusedMemberSlotLeavesAnIndependentAssignmentFit()
    {
        var owner = HandBuiltModel.Class("Holder<,>");
        var length = Slot(owner, "N", slots.Int);
        var other = Slot(owner, "T", slots.Int);
        var ring = HandBuiltSlots.Generic(HandBuiltModel.Class("Ring<,>"), "K", slots.ZeroOrPositive);
        _ = Slot(ring, "L", slots.Int);
        IMistType[] arguments = [length, slots.Literal(4)];
        var target = Member(owner, ring, arguments, arguments, property: false);

        var findings = Assign(owner, target, slots.Closed(ring, slots.Literal(3), other));

        Assert.Collection(findings,
            refusal => Assert.Equal("MIST0279", refusal.Number.Value),
            fit =>
            {
                Assert.Equal("MIST0626", fit.Number.Value);
                Assert.Contains("'T' and '4'", fit.Message, StringComparison.Ordinal);
            });
    }

    [Fact]
    public void AnOwnerWhereProvesTheMemberClosingWhileItsAssignmentStillOwesAFit()
    {
        var owner = HandBuiltModel.Class("Holder<,>");
        var minimum = Slot(owner, "A", slots.Int);
        var length = Slot(owner, "N", slots.Int);
        minimum.Refinement = new ConjunctionPattern(HandBuiltModel.Node(), slots.Int,
            [slots.Refinements.Compare(slots.Int, ComparisonKind.GreaterThanOrEqual, 0),
                slots.Refinements.Compare(slots.Int, ComparisonKind.LessThanOrEqual, new TypeReferenceExpression(HandBuiltModel.Node(), length))]);
        minimum.RefinementNode = minimum.Refinement.Node;
        var ring = HandBuiltSlots.Generic(HandBuiltModel.Class("Ring<>"), "K", slots.ZeroOrPositive);
        var target = Member(owner, ring, [length], [length], property: false);

        var fit = Assert.Single(Assign(owner, target, slots.Closed(ring, slots.Literal(3))));

        Assert.Equal("MIST0626", fit.Number.Value);
        Assert.Contains("'3' and 'N'", fit.Message, StringComparison.Ordinal);
    }

    private Expression Member(ClassType owner, MemberType ring, IMistType[] declared, IMistType[] reached, bool property, Expression? receiver = null)
    {
        var declaration = HandBuiltModel.Node();
        var written = HandBuiltModel.Node();
        written.Parent = declaration;
        slots.Refinements.Built.Model.ConstructorConstraintClosures.RecordType(ring, declared, written, boundIn: new TypeScope(null, owner));
        var open = Optional(slots.Closed(ring, declared));
        var closed = Optional(slots.Closed(ring, reached));
        var at = HandBuiltModel.Node(4);
        if(property)
        {
            var item = new Property("Item", open, new MemberModifiers()) { DeclarationNode = declaration, DeclaringType = owner };
            return receiver is null
                ? new PropertyReferenceExpression(at, item, closed)
                : new MemberAccessExpression(at, receiver, item.Name, closed, member: new PropertyResult(item, owner, []));
        }

        var field = new Field("Item", open, OwnershipKind.Unrestricted, new MemberModifiers()) { DeclarationNode = declaration, DeclaringType = owner };
        return receiver is null
            ? new FieldReferenceExpression(at, field, closed)
            : new MemberAccessExpression(at, receiver, field.Name, closed, member: new FieldResult(field, owner, []));
    }

    private IMistType Optional(IMistType held)
    {
        return slots.Refinements.Built.Interner.GetOrCreateUnionType([held, slots.Refinements.Built.Type("Void")]);
    }

    private static TypeParameter Slot(MemberType owner, string name, IMistType domain)
    {
        var slot = new TypeParameter(name, owner.TypeParametersList.Count, owner.Scope, owner) { IsDependent = true, Domain = (MistType)domain };
        owner.TypeParametersList.Add(slot);
        return slot;
    }

    private IReadOnlyList<Diagnostic> Assign(ClassType owner, Expression target, IMistType type)
    {
        var value = new NewExpression(HandBuiltModel.Node(8), type, [], null, [], null);
        var assignment = new AssignmentExpression(HandBuiltModel.Node(6), target, value, target.Type);
        var body = HandBuiltModel.Block(HandBuiltRefinements.Evaluate(assignment));
        return slots.Refinements.Built.Analyze(new RefinementAnalyzer(), body, owner: owner);
    }
}