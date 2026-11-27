using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;

namespace Mist.Tests.Helpers;

internal sealed partial class LifetimeFragments
{
    public IMistType Task => TaskOf("Task<>", SubstructuralDiscipline.Relevant);

    public IMistType ValueTask => TaskOf("ValueTask<>", SubstructuralDiscipline.Linear);

    public IMistType TaskOf(string definition, SubstructuralDiscipline discipline)
    {
        var type = Model.Type(definition);
        type.Modifiers = new() { Discipline = discipline, IsIntrinsic = true };

        if(!type.MethodsList.Exists(method => method.Name == "Drop"))
        {
            type.MethodsList.Add(new Method("Drop", Int32, [], new MemberModifiers { IsIntrinsic = true }) { DeclaringType = type });
        }

        return Model.Interner.GetOrCreateConstructedType(type, [Int32]);
    }

    public Method Producing(IMistType task)
    {
        return new Method("Produce", task, [], new MemberModifiers { IsStatic = true }) { DeclaringType = Sink };
    }

    public Method Spending()
    {
        var spend = new Method("Spend", Void, [], default) { DeclaringType = Token, DeclaredThisTier = ThisTier.Owned };
        Token.MethodsList.Add(spend);
        return spend;
    }

    public static InvocationExpression Invoke(LocalVariable receiver, Method method)
    {
        var callee = new MemberAccessExpression(HandBuiltModel.Node(), Ref(receiver), method.Name, method.ReturnType);
        return new InvocationExpression(HandBuiltModel.Node(), callee, [], method.ReturnType, method, []);
    }
}