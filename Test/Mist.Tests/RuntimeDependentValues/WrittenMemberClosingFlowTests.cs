using Mist.Common.Diagnostics;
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
using Storm.Runtime;

namespace Mist.Tests.RuntimeDependentValues;

[Trait("Tier", "2")]
public sealed class WrittenMemberClosingFlowTests
{
    private readonly HandBuiltSlots slots = new();

    public enum WriteSite
    {
        Assignment,
        Initializer,
        Replacement,
    }

    [Theory]
    [InlineData(WriteSite.Assignment, false, false)]
    [InlineData(WriteSite.Assignment, true, false)]
    [InlineData(WriteSite.Assignment, false, true)]
    [InlineData(WriteSite.Assignment, true, true)]
    [InlineData(WriteSite.Initializer, false, true)]
    [InlineData(WriteSite.Initializer, true, true)]
    [InlineData(WriteSite.Replacement, false, false)]
    [InlineData(WriteSite.Replacement, true, true)]
    public void ARefusedMemberSlotDoesNotAlsoOweAWriteFit(WriteSite site, bool property, bool qualified)
    {
        var owner = HandBuiltModel.Class("Holder<>");
        var length = Slot(owner, "N", slots.Int);
        var ring = HandBuiltSlots.Generic(HandBuiltModel.Class("Ring<>"), "K", slots.ZeroOrPositive);
        var reached = qualified ? slots.Dependent("M") : length;
        var receiver = qualified ? HandBuiltRefinements.Local(slots.Closed(owner, reached), "holder") : null;
        var target = Member(owner, ring, [length], [reached], property, receiver);

        var findings = Write(site, owner, target, slots.Closed(ring, slots.Literal(3)));

        Assert.Equal("MIST0279", Assert.Single(findings).Number.Value);
    }

    [Theory]
    [InlineData(WriteSite.Assignment)]
    [InlineData(WriteSite.Initializer)]
    [InlineData(WriteSite.Replacement)]
    public void ARefusedMemberSlotLeavesAnIndependentWriteFit(WriteSite site)
    {
        var owner = HandBuiltModel.Class("Holder<,>");
        var length = Slot(owner, "N", slots.Int);
        var other = Slot(owner, "T", slots.Int);
        var ring = HandBuiltSlots.Generic(HandBuiltModel.Class("Ring<,>"), "K", slots.ZeroOrPositive);
        _ = Slot(ring, "L", slots.Int);
        IMistType[] arguments = [length, slots.Literal(4)];
        var target = Member(owner, ring, arguments, arguments, property: false);

        var findings = Write(site, owner, target, slots.Closed(ring, slots.Literal(3), other));

        Assert.Collection(findings,
            refusal => Assert.Equal("MIST0279", refusal.Number.Value),
            fit =>
            {
                Assert.Equal("MIST0626", fit.Number.Value);
                Assert.Contains("'T' and '4'", fit.Message, StringComparison.Ordinal);
            });
    }

    [Theory]
    [InlineData(WriteSite.Assignment)]
    [InlineData(WriteSite.Initializer)]
    [InlineData(WriteSite.Replacement)]
    public void AnOwnerWhereProvesTheMemberClosingWhileItsWriteStillOwesAFit(WriteSite site)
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

        var fit = Assert.Single(Write(site, owner, target, slots.Closed(ring, slots.Literal(3))));

        Assert.Equal("MIST0626", fit.Number.Value);
        Assert.Contains("'3' and 'N'", fit.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void AnAmbientBindingOrTupleElementPreservesWrittenSlotRefusals(bool tuple, bool otherSlotDiffers)
    {
        var owner = HandBuiltModel.Class("Holder<,>");
        var length = Slot(owner, "N", slots.Int);
        var other = Slot(owner, "T", slots.Int);
        var ring = HandBuiltSlots.Generic(HandBuiltModel.Class("Ring<,>"), "K", slots.ZeroOrPositive);
        _ = Slot(ring, "L", slots.Int);
        var declaration = HandBuiltModel.Node();
        var written = HandBuiltModel.Node();
        written.Parent = declaration;
        var fourth = slots.Literal(4);
        slots.Refinements.Built.Model.ConstructorConstraintClosures.RecordType(ring, [length, fourth], written, boundIn: new TypeScope(null, owner));
        var target = slots.Closed(ring, length, fourth);
        var value = new NewExpression(HandBuiltModel.Node(8), slots.Closed(ring, slots.Literal(3), otherSlotDiffers ? other : fourth), [], null, [], null);
        var statement = tuple
            ? TupleDeclaration(target, value, declaration)
            : new WithBlockStatement(value, HandBuiltModel.Block(), keyType: target) { DeclarationNode = declaration };

        var findings = slots.Refinements.Built.Analyze(new RefinementAnalyzer(), HandBuiltModel.Block(statement), owner: owner);

        string[] expected = otherSlotDiffers ? ["MIST0279", "MIST0626"] : ["MIST0279"];
        Assert.Equal(expected, findings.Select(d => d.Number.Value));
        if(otherSlotDiffers)
        {
            Assert.Contains("'T' and '4'", findings[1].Message, StringComparison.Ordinal);
        }
    }

    private Statement TupleDeclaration(IMistType target, Expression value, SyntaxNode declaration)
    {
        var type = slots.Refinements.Built.Interner.GetOrCreateTupleType([target, slots.Int]);
        var literal = new TupleLiteralExpression(HandBuiltModel.Node(6), [value, slots.Refinements.Literal(1)], [null, null], type) { IsTargetTyped = true };
        var local = new LocalVariable("tuple", type) { DeclarationNode = declaration };
        return new LocalDeclarationStatement(local, literal);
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

    private IReadOnlyList<Diagnostic> Write(WriteSite site, ClassType owner, Expression target, IMistType type)
    {
        var value = new NewExpression(HandBuiltModel.Node(8), type, [], null, [], null);
        var node = HandBuiltModel.Node(6);
        Expression write = site switch
        {
            WriteSite.Initializer => Initialize(owner, target, value),
            WriteSite.Replacement => new ReplaceExpression(node, target, value, target.Type),
            _ => new AssignmentExpression(node, target, value, target.Type),
        };
        var body = HandBuiltModel.Block(HandBuiltRefinements.Evaluate(write));
        return slots.Refinements.Built.Analyze(new RefinementAnalyzer(), body, owner: owner);
    }

    private static NewExpression Initialize(ClassType owner, Expression target, Expression value)
    {
        var member = target switch
        {
            MemberAccessExpression access => access.Member,
            FieldReferenceExpression field => new FieldResult(field.Field, owner, []),
            PropertyReferenceExpression property => new PropertyResult(property.Property, owner, []),
            _ => throw new ArgumentException(nameof(target)),
        };
        var entry = new ObjectInitializerAssignment(HandBuiltModel.Node(6), "Item", value, target.Type, member: member);
        var type = target is MemberAccessExpression qualified ? qualified.Receiver.Type : owner;
        return new NewExpression(HandBuiltModel.Node(4), type, [], null, [entry], null);
    }
}