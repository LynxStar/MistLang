using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

/// <summary>
/// An internal member is refused from another project (full-accessibility-model Requirement 7.3). No requirement gives a
/// private member of a block a domain, so one that names only public types is admitted. A newtype's clone repeats its
/// source's body, which is judged where the source is written: the clone is judged only for a source in another project,
/// for the hidden types its members name.
/// </summary>
internal static class ExtensionReach
{
    public static ExtensionUse? Of(object node)
    {
        return node switch
        {
            InvocationExpression { Method: { } method } call => Of(call, (call.Receiver as MemberAccessExpression)?.Receiver, method),
            FunctionReferenceExpression { Method: { } method } reference => Of(reference, reference.Receiver, method),
            ExtensionPropertyAccessExpression { Block: { DeclarationNode: not null } block, Property: var property } access =>
                new ExtensionUse(access, access.Receiver.Type, block, property.Name, property.Modifiers, Exposures.Of(block, property)),
            _ => null,
        };
    }

    public static ExtensionRefusal? Decide(MistType? owner, MistAssembly? assembly, ExtensionUse use)
    {
        var receiver = use is { Modifiers.IsStatic: false, Block.ResolvedReceiverType: { } extended }
            ? AccessDomains.Unreached(owner, assembly, extended)
            : null;

        var isThroughHidden = use.Through is { } through && AccessDomains.Unreached(owner, assembly, through) is not null;

        if(owner is ConcreteType { CloneSource: { } source } && (isThroughHidden || source.Assembly == assembly))
        {
            return null;
        }

        if(use.Modifiers.Accessibility == Accessibility.Public)
        {
            return receiver is null ? null : new ExtensionRefusal(use, receiver, IsMember: false, isThroughHidden);
        }

        var hidden = receiver ?? use.Exposed.Select(exposure => AccessDomains.Unreached(owner, assembly, exposure.Exposed)).FirstOrDefault(type => type is not null);
        return hidden is null && !IsOutsideProject(owner, assembly, use) ? null : new ExtensionRefusal(use, hidden, IsMember: true, isThroughHidden);
    }

    private static bool IsOutsideProject(MistType? owner, MistAssembly? assembly, ExtensionUse use)
    {
        return use is { Modifiers.Accessibility: Accessibility.Internal, Block.Assembly: { } declaring }
            && declaring != assembly && owner is not ConcreteType { CloneSource: not null };
    }

    private static ExtensionUse? Of(Expression at, Expression? receiver, Method called)
    {
        var method = called.SourceDeclaration ?? called;
        return method.DeclaringBlock is { DeclarationNode: not null } block
            ? new ExtensionUse(at, receiver?.Type, block, method.Name, method.Modifiers, Exposures.Of(block, method))
            : null;
    }
}

internal sealed record ExtensionUse(
    Expression At, IMistType? Through, ExtensionBlock Block, string Name, MemberModifiers Modifiers, IEnumerable<Exposure> Exposed);

internal sealed record ExtensionRefusal(ExtensionUse Use, MistType? Hidden, bool IsMember, bool IsThroughHidden);