using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Helpers;

internal sealed partial class LifetimeFragments
{
    public ClassType Text => Model.Type("String");

    public UnionType TokenOrText => new([Text, Token]);

    public IMistType Task => TaskOf("Task<>", SubstructuralDiscipline.Relevant);

    public IMistType ValueTask => TaskOf("ValueTask<>", SubstructuralDiscipline.Linear);

    public UnionType Optional(IMistType member)
    {
        return new UnionType([member, Void]);
    }

    public Method Storing()
    {
        var parameter = new Parameter("s", Task);
        var slot = new Field("Pending", Task, OwnershipKind.Unrestricted, default) { DeclaringType = Holder };
        return Function("Keep", HandBuiltModel.Block(Run(Store(slot, Ref(parameter)))), parameter);
    }

    public IMistType ValueTaskOf(IMistType result)
    {
        return TaskOf("ValueTask<>", SubstructuralDiscipline.Linear, result);
    }

    public IMistType TaskOf(IMistType result)
    {
        return TaskOf("Task<>", SubstructuralDiscipline.Relevant, result);
    }

    private IMistType TaskOf(string definition, SubstructuralDiscipline discipline, IMistType? result = null)
    {
        var type = Model.Type(definition);
        type.Modifiers = new() { Discipline = discipline, IsIntrinsic = true };

        if(!type.MethodsList.Exists(method => method.Name == "Drop"))
        {
            type.MethodsList.Add(new Method("Drop", Int32, [], new MemberModifiers { IsIntrinsic = true }) { DeclaringType = type });
        }

        return Model.Interner.GetOrCreateConstructedType(type, [result ?? Int32]);
    }
}