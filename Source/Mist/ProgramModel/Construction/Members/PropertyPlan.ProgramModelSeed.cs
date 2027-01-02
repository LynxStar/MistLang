using Mist.Generated;
using Mist.ProgramModel.Model.Members;

namespace Mist.ProgramModel.Construction.Members;

internal enum PropertyForm : byte
{
    Unknown,
    Expression,
    Block
}

internal enum AccessorSlot : byte
{
    Unknown,
    Getter,
    Setter,
    Init
}

internal readonly struct PropertyPlan
{
    public bool RefuseAsync { get; }
    public bool ValidateIntrinsic { get; }
    public bool ValidContainer { get; }
    public bool RefuseBody { get; }

    public PropertyPlan(MemberModifiers owner, bool intrinsicHost, bool admitsBody)
    {
        RefuseAsync = owner.IsAsync;
        ValidateIntrinsic = owner.IsIntrinsic;
        ValidContainer = intrinsicHost || admitsBody;
        RefuseBody = owner.IsIntrinsic && !admitsBody;
    }

    public static PropertyForm Form(PropertyDeclarationNode node)
    {
        if(node is ExpressionBodiedPropertyPropertyDeclarationNode)
        {
            return PropertyForm.Expression;
        }

        if(node is BlockPropertyPropertyDeclarationNode)
        {
            return PropertyForm.Block;
        }

        return PropertyForm.Unknown;
    }

    public static bool AdmitsBody(BlockPropertyPropertyDeclarationNode node, bool hostAllows)
    {
        if(!hostAllows)
        {
            return false;
        }

        for(var i = 0; i < node.Accessors.Length; i++)
        {
            var accessor = node.Accessors[i];
            if(accessor is AutoGetAccessorAccessorDeclarationNode or AutoSetAccessorAccessorDeclarationNode
                or AutoInitAccessorAccessorDeclarationNode)
            {
                return false;
            }
        }

        return true;
    }

    public static ExpressionNode? Initializer(BlockPropertyPropertyDeclarationNode node, bool isAbstract)
    {
        if(isAbstract)
        {
            return null;
        }

        return node.Initializer;
    }

    public static bool Empty(bool hasGetter, bool hasSetter)
    {
        return !hasGetter && !hasSetter;
    }

    public static bool RefuseExtensionAuto(bool isExtension, bool isAuto)
    {
        return isExtension && isAuto;
    }

    public bool RefuseAccessorBody(bool isAuto)
    {
        return RefuseBody && !isAuto;
    }
}

internal readonly struct AccessorShape
{
    public AccessorSlot Slot { get; }
    public bool IsAuto { get; }
    public AccessorPromiseNode? Promise { get; }
    public ModifierNode? Modifier { get; }
    public BlockNode? Body { get; }
    public ExpressionNode? Expression { get; }

    private AccessorShape(AccessorSlot slot, bool isAuto, AccessorPromiseNode? promise, ModifierNode? modifier,
        BlockNode? body, ExpressionNode? expression)
    {
        Slot = slot;
        IsAuto = isAuto;
        Promise = promise;
        Modifier = modifier;
        Body = body;
        Expression = expression;
    }

    public static AccessorShape Read(AccessorDeclarationNode node)
    {
        if(node is AutoGetAccessorAccessorDeclarationNode autoGet)
        {
            return new AccessorShape(AccessorSlot.Getter, true, autoGet.Promise, autoGet.AccessorModifier, null, null);
        }

        if(node is BlockGetAccessorAccessorDeclarationNode blockGet)
        {
            return new AccessorShape(AccessorSlot.Getter, false, blockGet.Promise, blockGet.AccessorModifier, blockGet.Body, null);
        }

        if(node is ExpressionGetAccessorAccessorDeclarationNode expressionGet)
        {
            return new AccessorShape(AccessorSlot.Getter, false, expressionGet.Promise, expressionGet.AccessorModifier, null, expressionGet.Expression);
        }

        if(node is AutoSetAccessorAccessorDeclarationNode autoSet)
        {
            return new AccessorShape(AccessorSlot.Setter, true, autoSet.Promise, autoSet.AccessorModifier, null, null);
        }

        if(node is BlockSetAccessorAccessorDeclarationNode blockSet)
        {
            return new AccessorShape(AccessorSlot.Setter, false, blockSet.Promise, blockSet.AccessorModifier, blockSet.Body, null);
        }

        if(node is ExpressionSetAccessorAccessorDeclarationNode expressionSet)
        {
            return new AccessorShape(AccessorSlot.Setter, false, expressionSet.Promise, expressionSet.AccessorModifier, null, expressionSet.Expression);
        }

        if(node is AutoInitAccessorAccessorDeclarationNode autoInit)
        {
            return new AccessorShape(AccessorSlot.Init, true, autoInit.Promise, autoInit.AccessorModifier, null, null);
        }

        if(node is BlockInitAccessorAccessorDeclarationNode blockInit)
        {
            return new AccessorShape(AccessorSlot.Init, false, blockInit.Promise, blockInit.AccessorModifier, blockInit.Body, null);
        }

        if(node is ExpressionInitAccessorAccessorDeclarationNode expressionInit)
        {
            return new AccessorShape(AccessorSlot.Init, false, expressionInit.Promise, expressionInit.AccessorModifier, null, expressionInit.Expression);
        }

        return new AccessorShape(AccessorSlot.Unknown, false, null, null, null, null);
    }
}