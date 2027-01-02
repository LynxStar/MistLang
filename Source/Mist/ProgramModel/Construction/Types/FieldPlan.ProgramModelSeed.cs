using Mist.Generated;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;

namespace Mist.ProgramModel.Construction.Types;

internal readonly struct FieldPlan
{
    public OwnershipKind Ownership { get; }
    public ExpressionNode? Initializer { get; }
    public bool RefuseAsync { get; }
    public bool ValidateIntrinsic { get; }
    public bool IsPublic { get; }

    public FieldPlan(FieldDeclarationNode node, MemberModifiers modifiers)
    {
        Ownership = Written(node.OwnershipSpecifier);
        Initializer = node.Initializer;
        RefuseAsync = modifiers.IsAsync;
        ValidateIntrinsic = modifiers.IsIntrinsic;
        IsPublic = modifiers.Accessibility == Accessibility.Public;
    }

    public static OwnershipKind Written(OwnershipSpecifierNode? specifier)
    {
        if(specifier is OwnedSpecifierOwnershipSpecifierNode)
        {
            return OwnershipKind.Owned;
        }

        if(specifier is BorrowedSpecifierOwnershipSpecifierNode)
        {
            return OwnershipKind.Borrowed;
        }

        if(specifier is FrozenSpecifierOwnershipSpecifierNode)
        {
            return OwnershipKind.Frozen;
        }

        return OwnershipKind.Unrestricted;
    }
}