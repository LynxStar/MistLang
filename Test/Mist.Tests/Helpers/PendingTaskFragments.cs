using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Helpers;

internal sealed class PendingTaskFragments
{
    public PendingTaskFragments()
    {
        Definition = Owned.Model.Type("Task<>");
        Definition.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant, IsIntrinsic = true };
        Drop = new Method("Drop", Owned.Int32, [], new MemberModifiers { IsIntrinsic = true }) { DeclaringType = Definition };
        Definition.MethodsList.Add(Drop);
        Task = Owned.Model.Interner.GetOrCreateConstructedType(Definition, [Owned.Int32]);
        var valueTask = Owned.Model.Type("ValueTask<>");
        valueTask.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Linear, IsIntrinsic = true };
        ValueTask = Owned.Model.Interner.GetOrCreateConstructedType(valueTask, [Owned.Int32]);
        Work = Async("Work", Task, Tiered("e", Owned.Engine, OwnershipKind.Borrowed));
    }

    public OwnedSlotFragments Owned { get; } = new();

    public ClassType Definition { get; }

    public Method Drop { get; }

    public IMistType Task { get; }

    public IMistType ValueTask { get; }

    public Method Work { get; }

    public IMistType TaskOf(IMistType result)
    {
        return Owned.Model.Interner.GetOrCreateConstructedType(Definition, [result]);
    }

    public InvocationExpression Await(Expression awaited)
    {
        return new InvocationExpression(HandBuiltModel.Node(), new MemberAccessExpression(HandBuiltModel.Node(), awaited, "Drop", Owned.Int32), [], Owned.Int32, Drop, []);
    }

    public static Method Async(string name, IMistType returns, params Parameter[] parameters)
    {
        return new Method(name, returns, [.. parameters], new MemberModifiers { IsStatic = true, IsAsync = true, Accessibility = Accessibility.Public });
    }

    public static Parameter Tiered(string name, IMistType type, OwnershipKind ownership, bool isRef = false, bool isReadonly = false)
    {
        return new Parameter(name, type, new ParameterModifier(isReadonly, isRef, ownership)) { DeclarationNode = DeclarationFragments.At<ParameterNode>(41) };
    }

    public static InvocationExpression Invoke(Method method, bool inAsync, params Expression[] arguments)
    {
        return new InvocationExpression(
            HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), method), arguments, method.ReturnType, method,
            [.. method.ParametersList.Select(parameter => parameter.Type)])
        {
            InAsyncContext = inAsync,
        };
    }
}