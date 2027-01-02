using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal sealed record ClrCatchAdapter(ResultTypes Result, bool Awaits)
{
    public ConstructedType? AdaptedStorage => Awaits ? Result.Type : null;
}

internal static class ClrCatch
{
    public static bool Is(Method? method)
    {
        return method is { Modifiers: { IsIntrinsic: true, IsStatic: true }, Name: "Catch" or "CatchDecimal", DeclaringBlock: { } block }
            && Declares(block, method.Name);
    }

    public static bool IsKeyTable(Method? method)
    {
        return method is { Modifiers: { IsIntrinsic: true, IsStatic: true }, Name: "Associate" or "Associated", DeclaringBlock: { } block }
            && Declares(block, method.Name);
    }

    public static bool Declares(IMethodHost host, string name)
    {
        return CallableDeclaration.DeclaresCatch((IGenericDeclaration)host, name, HostScopes.Instance, TypeReading.Instance);
    }

    public static (IMistType ReturnType, ClrCatchAdapter? Adapter) Adapt(
        Method method, IMistType declared, Func<IMistType, IMistType>? task, TypeInterner interner)
    {
        if(!Is(method) || ResultTypes.Of(declared) is not { } result)
        {
            return (declared, null);
        }

        if(TaskResult.Of(TaskResult.Unaliased(result.Success)) is not { } completion)
        {
            return (declared, new ClrCatchAdapter(result, Awaits: false));
        }

        if(task is null)
        {
            return (declared, null);
        }

        var storage = interner.GetOrCreateConstructedType(result.Type.Definition, [completion, result.Error]);
        var adapted = task(storage);

        return (adapted, adapted is ErrorType ? null : new ClrCatchAdapter(result with { Type = storage, Success = completion }, Awaits: true));
    }
}