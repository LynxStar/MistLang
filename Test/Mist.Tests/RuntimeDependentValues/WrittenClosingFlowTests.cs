using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.RuntimeDependentValues;

[Trait("Tier", "2")]
public sealed class WrittenClosingFlowTests
{
    private readonly HandBuiltSlots slots = new();

    [Theory]
    [InlineData(2, null)]
    [InlineData(1, "MIST0278")]
    public void AForwardedSlotsOwnRefinementCanProveABoundOnAConstant(int floor, string? diagnostic)
    {
        var caller = HandBuiltModel.Class("Caller<>");
        var capacity = Slot(caller, "N");
        Where(capacity, Compare(ComparisonKind.GreaterThanOrEqual, floor));
        var scope = new TypeScope(null, caller);
        var call = ConstantClosing(capacity, scope);

        Expect(Analyze(HandBuiltModel.Block(call)), diagnostic);
    }

    [Theory]
    [InlineData(2, true, null)]
    [InlineData(1, true, "MIST0278")]
    [InlineData(2, false, "MIST0278")]
    public void AGuardProvesAConstantClosingOnlyOnItsPath(int floor, bool inside, string? diagnostic)
    {
        var caller = HandBuiltSlots.Generic(HandBuiltModel.Class("Caller<>"), "N", slots.ZeroOrPositive);
        var capacity = caller.TypeParametersList[0];
        var call = ConstantClosing(capacity, new TypeScope(null, caller));
        var test = slots.Refinements.Binary(Read(capacity), BinaryOperatorKind.GreaterThanOrEqual, slots.Refinements.Literal(floor));
        var branch = new IfStatement(test, inside ? HandBuiltModel.Block(call) : HandBuiltModel.Block(), null);

        Expect(Analyze(inside ? HandBuiltModel.Block(branch) : HandBuiltModel.Block(branch, call)), diagnostic);
    }

    [Theory]
    [InlineData(0, null)]
    [InlineData(-1, "MIST0279")]
    public void AGuardCanProveTheOwnContractOfAForwardedSlotInALocalType(int floor, string? diagnostic)
    {
        var caller = HandBuiltModel.Class("Caller<>");
        var length = Slot(caller, "N");
        var target = HandBuiltSlots.Generic(HandBuiltModel.Class("Nonnegative<>"), "Length", slots.ZeroOrPositive);
        var statement = HandBuiltModel.Node();
        var written = HandBuiltModel.Node();
        written.Parent = statement;
        var local = new LocalVariable("value", slots.Closed(target, length)) { DeclarationNode = statement };
        slots.Refinements.Built.Model.ConstructorConstraintClosures.RecordType(target, [length], written, boundIn: new TypeScope(null, caller));
        var guard = slots.Refinements.Binary(Read(length), BinaryOperatorKind.GreaterThanOrEqual, slots.Refinements.Literal(floor));
        var body = HandBuiltModel.Block(new IfStatement(guard, HandBuiltModel.Block(new LocalDeclarationStatement(local, null)), null));

        Expect(Analyze(body), diagnostic);
    }

    [Theory]
    [InlineData(2, false, 0, null)]
    [InlineData(2, true, 0, "MIST0279")]
    [InlineData(3, false, 0, null)]
    [InlineData(3, false, 1, "MIST0279")]
    public void ForwardingUsesEveryEnclosingSlotRelation(int arity, bool swapped, int slack, string? diagnostic)
    {
        var pair = HandBuiltModel.Class("Pair");
        var a = Slot(pair, "A");
        var b = Slot(pair, "B");
        Where(a, new ConjunctionPattern(HandBuiltModel.Node(), slots.Int,
            [Compare(ComparisonKind.GreaterThanOrEqual, 0), Compare(ComparisonKind.LessThanOrEqual, Read(b))]));
        var last = b;
        if(arity == 3)
        {
            last = Slot(pair, "C");
            var limit = slack == 0 ? Read(last)
                : slots.Refinements.Binary(Read(last), BinaryOperatorKind.Add, slots.Refinements.Literal(slack), slots.Int);
            Where(b, Compare(ComparisonKind.LessThanOrEqual, limit));
        }

        var arguments = pair.TypeParametersList.Select(parameter => (IMistType)(swapped && ReferenceEquals(parameter, b) ? a : last)).ToArray();
        var closing = new NewExpression(HandBuiltModel.Node(), slots.Closed(pair, arguments), [], null, [], null);
        slots.Refinements.Built.Model.ConstructorConstraintClosures.RecordType(pair, arguments, closing.Node, boundIn: new TypeScope(null, pair));

        var findings = Analyze(HandBuiltModel.Block(HandBuiltRefinements.Evaluate(closing)));
        Expect(findings, diagnostic);
        if(swapped)
        {
            Assert.Contains("<= B", findings[0].Message, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData(0, null)]
    [InlineData(-1, "MIST0279")]
    public void AMethodsWhereCanProveTheOwnersForwardedSlot(int floor, string? diagnostic)
    {
        var owner = HandBuiltModel.Class("Owner<>");
        var outer = Slot(owner, "A");
        var scope = new MethodScope(new TypeScope(null, owner));
        var method = new Method("Read", slots.Int, [], new MemberModifiers()) { Scope = scope, DeclaringType = owner };
        var inner = new TypeParameter("B", 0, scope, owner) { IsDependent = true, Domain = (MistType)slots.Int, DeclaringMethod = method };
        scope.DeclareType(inner.Name, inner);
        method.TypeParametersList.Add(inner);
        Where(inner, new ConjunctionPattern(HandBuiltModel.Node(), slots.Int,
            [Compare(ComparisonKind.GreaterThanOrEqual, floor), Compare(ComparisonKind.LessThanOrEqual, Read(outer))]));
        var target = HandBuiltSlots.Generic(HandBuiltModel.Class("Nonnegative<>"), "Length", slots.ZeroOrPositive);
        var written = new TypeReferenceExpression(HandBuiltModel.Node(), slots.Closed(target, outer));
        slots.Refinements.Built.Model.ConstructorConstraintClosures.RecordType(target, [outer], written.Node, boundIn: scope);

        Expect(Analyze(HandBuiltModel.Block(HandBuiltRefinements.Evaluate(written))), diagnostic);
    }

    private ExpressionStatement ConstantClosing(TypeParameter capacity, Scope scope)
    {
        var buffer = HandBuiltModel.Class("Buffer<>");
        var limit = Slot(buffer, "Capacity");
        var methodScope = new MethodScope(new TypeScope(null, buffer)) { IsStatic = true };
        var method = new Method("FromSource", slots.Int, [], new MemberModifiers { IsStatic = true }) { Scope = methodScope, DeclaringType = buffer };
        var size = new TypeParameter("SourceSize", 0, methodScope, buffer) { IsDependent = true, Domain = (MistType)slots.Int, DeclaringMethod = method };
        method.TypeParametersList.Add(size);
        Where(size, Compare(ComparisonKind.LessThanOrEqual, Read(limit)));
        var argument = slots.Literal(2);
        var reference = new MethodReferenceExpression(HandBuiltModel.Node(), method, [argument]);
        var written = new InvocationExpression(HandBuiltModel.Node(), reference, [], slots.Int, method, []);
        var closing = TypeSubstitution.Empty.With(limit, capacity).With(size, argument);
        slots.Refinements.Built.Model.ConstructorConstraintClosures.RecordMethod(method, [argument], closing, written.Node, scope);
        return HandBuiltRefinements.Evaluate(written);
    }

    private TypeParameter Slot(MemberType owner, string name)
    {
        var slot = new TypeParameter(name, owner.TypeParametersList.Count, owner.Scope, owner) { IsDependent = true, Domain = (MistType)slots.Int };
        owner.TypeParametersList.Add(slot);
        return slot;
    }

    private ComparisonPattern Compare(ComparisonKind kind, object bound)
    {
        return slots.Refinements.Compare(slots.Int, kind, bound);
    }

    private static void Where(TypeParameter slot, Pattern refinement)
    {
        slot.Refinement = refinement;
        slot.RefinementNode = refinement.Node;
    }

    private static TypeReferenceExpression Read(TypeParameter slot)
    {
        return new TypeReferenceExpression(HandBuiltModel.Node(), slot);
    }

    private IReadOnlyList<Diagnostic> Analyze(Block body)
    {
        return slots.Refinements.Built.Analyze(new RefinementAnalyzer(), body);
    }

    private static void Expect(IReadOnlyList<Diagnostic> findings, string? diagnostic)
    {
        if(diagnostic is null)
        {
            Assert.Empty(findings);
        }
        else
        {
            Assert.Equal(diagnostic, Assert.Single(findings).Number.Value);
        }
    }
}