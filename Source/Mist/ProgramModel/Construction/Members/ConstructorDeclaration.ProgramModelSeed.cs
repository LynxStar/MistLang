using Mist.Generated;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;

namespace Mist.ProgramModel.Construction.Members;

internal enum ConstructorRefusal
{
    Async,
    ReceiverTier,
}

internal interface IConstructorSteps
{
    ThisTier? DeclaredThisTier { get; }
    MemberModifiers ResolveSignature();
    void SetStatic(bool isStatic);
    void ResolveConstraints();
    void Refuse(ConstructorRefusal refusal);
    void Create(WrittenChain chain);
    void BuildAttributes();
    void Publish();
}

internal static class ConstructorDeclaration
{
    public static void Declare(ConstructorDeclarationNode node, IConstructorSteps steps)
    {
        var modifiers = steps.ResolveSignature();
        steps.SetStatic(modifiers.IsStatic);
        steps.ResolveConstraints();

        if(modifiers.IsAsync)
        {
            steps.Refuse(ConstructorRefusal.Async);
        }

        if(steps.DeclaredThisTier is not null)
        {
            steps.Refuse(ConstructorRefusal.ReceiverTier);
        }

        steps.Create(WrittenChain.Read(node.Chain));
        steps.BuildAttributes();
        steps.Publish();
    }
}