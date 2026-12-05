using Mist.Common.Source;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.Tests.RuntimeDependentValues;

/// <summary>
/// The capture a receiver's own slot becomes is named by the whole receiver it is read through, so a
/// refusal names the slot the reader wrote (runtime-dependent-values Requirement 7.6).
/// </summary>
[Trait("Tier", "1")]
public sealed class ReceiverSlotNamingTests
{
    private static SyntaxNode Written(string text)
    {
        return new TrueLiteralExpressionPrimaryNode
        {
            Span = new Storm.Runtime.SourceSpan(0, text.Length),
            Origin = new ParsedOrigin(new SourceText("hand-built.mist", text)),
        };
    }

    [Fact]
    public void ASlotReadThroughAMemberIsNamedByTheMembersWholeReceiver()
    {
        var slots = new HandBuiltSlots();
        var ring = HandBuiltSlots.Generic(HandBuiltModel.Class("Ring<>"), "Capacity", slots.ZeroOrPositive);
        var holder = HandBuiltSlots.Generic(HandBuiltModel.Class("Hd<>"), "K", slots.ZeroOrPositive);
        var field = new Field("F2", slots.Closed(ring, holder.TypeParametersList[0]), OwnershipKind.Unrestricted, new MemberModifiers()) { DeclaringType = holder };
        var made = slots.Capture(new LocalVariable("m", slots.Int), slots.Int);
        var h = new LocalReferenceExpression(Written("h"), new LocalVariable("h", slots.Closed(holder, made.Value)));
        var closing = slots.Closed(ring, made.Value);
        var reached = new MemberAccessExpression(Written(".F2"), h, field.Name, closing, member: new FieldResult(field, holder, []));

        var (_, captures) = ReceiverSlots.Own(reached, closing, slots.Refinements.Built.Interner);

        Assert.Equal("h.F2.Capacity", Assert.Single(captures).Name);
        Assert.Equal("h.K", Assert.Single(ReceiverSlots.Own(h, (ConstructedType)h.Type, slots.Refinements.Built.Interner).Captures).Name);
    }
}