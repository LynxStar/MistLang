using Mist.Generated;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

/// <summary>
/// ownership-v3 Requirement 6.5 at every store the binder makes into an owned slot, the coalescing one included: a lease stored
/// into an owned local or an owned type's field, by '=' or by '??=', is cloned beneath the store and nowhere else, while a value
/// an owned local holds is moved and a store into a slot that owns nothing is left alone.
/// </summary>
[Trait("Tier", "2")]
public sealed class CoalescingLeaseCloneBindingTests
{
    [Theory]
    [InlineData("=", "an owned local", "a frozen parameter", true)]
    [InlineData("??=", "an owned local", "a frozen parameter", true)]
    [InlineData("=", "a field of an owned type", "a frozen parameter", true)]
    [InlineData("??=", "a field of an owned type", "a frozen parameter", true)]
    [InlineData("??=", "an owned local", "an owned local", false)]
    [InlineData("??=", "a field of an owned type", "an owned local", false)]
    [InlineData("??=", "a local of no tier", "a frozen parameter", false)]
    public void ALeaseStoredIntoAnOwnedSlotIsClonedBeneathTheStoreWhateverItsOperator(string operation, string destination, string source, bool cloned)
    {
        var f = new BindingFragments();
        var gear = HandBuiltModel.OwnedClass("Gear");
        gear.MethodsList.Add(new Method("Clone", gear, [], new MemberModifiers { IsOwned = true, Accessibility = Accessibility.Public }) { DeclaringType = gear });
        var holder = HandBuiltModel.OwnedClass("Holder");
        var optional = f.Built.Interner.GetOrCreateUnionType([gear, f.Built.Type("Void")]);
        holder.FieldsList.Add(new Field("Slot", optional, OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = holder });
        f.Register(gear);
        f.Register(holder);
        Declare(f, "u", optional, destination == "a local of no tier" ? OwnershipKind.Unrestricted : OwnershipKind.Owned);
        Declare(f, "h", holder, OwnershipKind.Owned);
        Declare(f, "k", gear, OwnershipKind.Frozen, parameter: true);
        Declare(f, "o", gear, OwnershipKind.Owned);
        var target = destination == "a field of an owned type"
            ? BindingFragments.Expression(BindingFragments.Identifier("h"), new MemberAccessSuffixPostfixSuffixNode { Name = BindingFragments.Token("Slot") })
            : BindingFragments.Expression(BindingFragments.Identifier("u"));
        var value = BindingFragments.Expression(BindingFragments.Identifier(source == "a frozen parameter" ? "k" : "o"));

        var assignment = Assert.IsType<AssignmentExpression>(ExpressionBinder.BindExpression(Assign(target, value, operation), f.Binding, f.Builder));

        Assert.Equal(operation == "??=", assignment.IsCoalescing);
        Assert.IsNotType<CloneExpression>(assignment.Target);
        var stored = Unconverted(assignment.Value);
        Assert.Equal(cloned, stored is CloneExpression);
        _ = Assert.IsType<LocalReferenceExpression>(stored is CloneExpression clone ? Unconverted(clone.Source) : stored);
    }

    private static Expression Unconverted(Expression value)
    {
        return value is ImplicitConversionExpression { Operator: null } conversion ? Unconverted(conversion.Operand) : value;
    }

    private static void Declare(BindingFragments f, string name, IMistType type, OwnershipKind ownership, bool parameter = false)
    {
        var local = new LocalVariable(name, type)
        {
            Ownership = ownership,
            Parameter = parameter ? new Parameter(name, type, new ParameterModifier(false, false, ownership)) : null,
        };
        f.Scope.DeclareLocal(local, HandBuiltModel.Node(30), f.Diagnostics);
    }

    private static AssignmentFormExpressionNode Assign(ExpressionNode target, ExpressionNode value, string operation)
    {
        var assignment = (AssignmentFormExpressionNode)target;
        assignment.Assignment.Group0 = new() { Operator = BindingFragments.Token(operation), Value = value };
        return assignment;
    }
}