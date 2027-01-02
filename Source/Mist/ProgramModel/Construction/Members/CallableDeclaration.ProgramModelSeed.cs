using Mist.Generated;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Members;

internal enum BodyRefusal
{
    IntrinsicOnAbstract,
    BodyOnIntrinsic,
    IntrinsicOffIntrinsicType,
    BodyMissing,
}

internal interface IHostScopes
{
    bool IsInStandard(IGenericDeclaration host);
}

internal interface ICallableSteps : IHostScopes
{
    void Project(IParameter parameter);
    void Refuse(BodyRefusal refusal);
}

internal static class CallableDeclaration
{
    public static BlockNode? Bind(
        CallableBodyNode body, bool isIntrinsic, IReadOnlyList<IParameter> parameters, IGenericDeclaration host, string memberName,
        ICallableSteps steps, ITypeReading reading)
    {
        if(isIntrinsic)
        {
            foreach(var parameter in parameters)
            {
                steps.Project(parameter);
            }
        }

        BlockNode? block = null;
        if(body is CallableBlockBodyCallableBodyNode written)
        {
            block = written.Block;
        }

        if(isIntrinsic)
        {
            JudgeIntrinsic(block is not null, host, memberName, steps, reading);
        }
        else if(block is null && host is not IAbstractType)
        {
            steps.Refuse(BodyRefusal.BodyMissing);
        }

        return block;
    }

    public static bool AdmitsBody(IGenericDeclaration host, IHostScopes scopes)
    {
        return host is IConcreteType concrete && !concrete.Modifiers.IsIntrinsic && scopes.IsInStandard(host);
    }

    public static bool DeclaresCatch(IGenericDeclaration host, string name, IHostScopes scopes, ITypeReading reading)
    {
        return (name == "Catch" || name == "CatchDecimal" || name == "Associate" || name == "Associated")
            && host is IExtensionBlock block && block.NamespaceName == "Standard"
            && reading.ReceiverTypeOf(block) is IMistType receiver && receiver.FullyQualifiedName == "System.Exception"
            && scopes.IsInStandard(host);
    }

    private static void JudgeIntrinsic(bool hasBody, IGenericDeclaration host, string memberName, ICallableSteps steps, ITypeReading reading)
    {
        if(host is IAbstractType)
        {
            steps.Refuse(BodyRefusal.IntrinsicOnAbstract);
            return;
        }

        if(AdmitsBody(host, steps))
        {
            return;
        }

        if(hasBody)
        {
            steps.Refuse(BodyRefusal.BodyOnIntrinsic);
        }

        if(!(host is IConcreteType concrete && concrete.Modifiers.IsIntrinsic) && !DeclaresCatch(host, memberName, steps, reading))
        {
            steps.Refuse(BodyRefusal.IntrinsicOffIntrinsicType);
        }
    }
}