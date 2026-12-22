using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

/// <summary>
/// Refuses the use of an extension member only where its declaration names a type the use cannot reach. A member
/// that is not public and names public types alone is admitted from another project, against requirement 7.3 of
/// the accessibility spec, because programs that run today call one.
/// </summary>
internal static class ExtensionReach
{
    public static ExtensionUse? Of(object node)
    {
        return node switch
        {
            InvocationExpression { Method: { } method } call => Of(call, method),
            FunctionReferenceExpression { Method: { } method } reference => Of(reference, method),
            ExtensionPropertyAccessExpression { Block: { DeclarationNode: not null } block, Property: var property } access =>
                new ExtensionUse(access, block, property.Name, property.Modifiers, Exposures.Of(block, property)),
            _ => null,
        };
    }

    public static ExtensionRefusal? Decide(MistType? owner, MistAssembly? assembly, ExtensionUse use)
    {
        var receiver = use is { Modifiers.IsStatic: false, Block.ResolvedReceiverType: { } extended }
            ? AccessDomains.Unreached(owner, assembly, extended)
            : null;

        if(use.Modifiers.Accessibility == Accessibility.Public)
        {
            return receiver is null ? null : new ExtensionRefusal(use, receiver, IsMember: false);
        }

        var hidden = receiver ?? use.Exposed.Select(exposure => AccessDomains.Unreached(owner, assembly, exposure.Exposed)).FirstOrDefault(type => type is not null);
        return hidden is null ? null : new ExtensionRefusal(use, hidden, IsMember: true);
    }

    private static ExtensionUse? Of(Expression at, Method called)
    {
        var method = called.SourceDeclaration ?? called;
        return method.DeclaringBlock is { DeclarationNode: not null } block
            ? new ExtensionUse(at, block, method.Name, method.Modifiers, Exposures.Of(block, method))
            : null;
    }
}

internal sealed record ExtensionUse(
    Expression At, ExtensionBlock Block, string Name, MemberModifiers Modifiers, IEnumerable<Exposure> Exposed);

internal sealed record ExtensionRefusal(ExtensionUse Use, MistType Hidden, bool IsMember);