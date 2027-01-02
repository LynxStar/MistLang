using Mist.Generated;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Construction;

[Trait("Tier", "1")]
public sealed class MethodReturnPlanTests
{
    private static readonly HandBuiltModel Built = new();
    private readonly ClassType page = HandBuiltModel.OwnedClass("Page");

    [Theory]
    [InlineData("static int F() { }", true)]
    [InlineData("static int IProbe.F() { }", false)]
    [InlineData("int F() { }", false)]
    public void AQualifiedMemberIsNeverStatic(string text, bool expected)
    {
        Assert.Equal(expected, MethodShape.IsStatic(Parse(text)));
    }

    [Theory]
    [InlineData(true, false, true)]
    [InlineData(false, false, false)]
    [InlineData(true, true, false)]
    public void ALoanNeedsABodyThatRunsBeforeTheReturn(bool hasBody, bool isAsync, bool lends)
    {
        var input = new Parameter("input", page, ParameterModifier.ForQualification(OwnershipKind.Borrowed));

        var plan = MethodReturns.Plan(Parse("borrow(input) Page F() { }"), OwnershipKind.Unrestricted, null,
            new MemberModifiers { IsAsync = isAsync }, page, page, [input], hasBody, MethodReturnFacts.Instance);

        Assert.Equal(OwnershipKind.Borrowed, plan.Ownership);
        Assert.Equal(lends ? 0 : null, plan.Lender);
        Assert.Equal(!lends, plan.RefusesLoan);
    }

    [Theory]
    [InlineData("source", 0)]
    [InlineData("other", null)]
    public void RelocationLendsOnlyItsFirstParameterWithoutABody(string lender, int? expected)
    {
        var array = new ClassType("Array<,>", "Standard", null, null, null);
        var number = Built.Type("Int32");

        var plan = MethodReturns.Plan(Parse($"borrow({lender}) Page FromSource() {{ }}"), OwnershipKind.Unrestricted, array,
            new MemberModifiers { IsStatic = true, IsIntrinsic = true }, page, page,
            [new Parameter("source", number), new Parameter("other", number)], false, MethodReturnFacts.Instance);

        Assert.Equal((OwnershipKind.Borrowed, expected, expected is null), (plan.Ownership, plan.Lender, plan.RefusesLoan));
    }

    [Theory]
    [InlineData("T Make() { }", true, OwnershipKind.Owned, 0)]
    [InlineData("T Make() { }", false, OwnershipKind.Unrestricted, null)]
    [InlineData("borrowed T Make() { }", true, OwnershipKind.Borrowed, null)]
    public void AFactoryLendsOnlyWhereNoTierIsWritten(string text, bool isStatic, OwnershipKind expected, int? lender)
    {
        var (holder, slot) = Projected(OwnershipKind.Borrowed);
        var returned = new ConstructedType(holder, [slot]);
        var node = Parse(text);
        var written = node.ReturnOwnership is null ? OwnershipKind.Unrestricted : OwnershipKind.Borrowed;

        var plan = MethodReturns.Plan(node, written, holder, new MemberModifiers { IsStatic = isStatic }, returned, returned,
            [new Parameter("value", slot, ParameterModifier.ForQualification(OwnershipKind.Borrowed))], true, MethodReturnFacts.Instance);

        Assert.Equal((expected, lender, false), (plan.Ownership, plan.Lender, plan.RefusesLoan));
    }

    [Theory]
    [InlineData(OwnershipKind.Owned, true, OwnershipKind.Owned)]
    [InlineData(OwnershipKind.Owned, false, OwnershipKind.Owned)]
    [InlineData(OwnershipKind.Borrowed, true, OwnershipKind.Unrestricted)]
    public void AnOwnedProjectedResultIsReadThroughItsOptionalBeforeTheTask(OwnershipKind mode, bool optional, OwnershipKind expected)
    {
        var (holder, slot) = Projected(mode);
        IMistType declared = optional ? new UnionType([slot, Built.Type("Void")]) : slot;
        var wrapped = new ConstructedType(HandBuiltModel.Class("Task<>"), [declared]);

        var plan = MethodReturns.Plan(Parse("T Take() { }"), OwnershipKind.Unrestricted, holder, new MemberModifiers { IsAsync = true },
            declared, wrapped, [], true, MethodReturnFacts.Instance);

        Assert.Equal((expected, null, false), (plan.Ownership, plan.Lender, plan.RefusesLoan));
    }

    private static MethodDeclarationNode Parse(string text)
    {
        return ParsedSyntax.Parse(text, MistParser.WithPositions.ParseMethodDeclaration);
    }

    private static (ClassType Holder, TypeParameter Slot) Projected(OwnershipKind mode)
    {
        var holder = HandBuiltModel.OwnedClass("Box<>");
        var slot = new TypeParameter("T", 0, holder.Scope, holder) { ProjectedOwnership = mode };
        holder.TypeParametersList.Add(slot);
        return (holder, slot);
    }
}