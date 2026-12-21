using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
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
        if(name is not ("Catch" or "CatchDecimal" or "Associate" or "Associated") || host is not ExtensionBlock
            { NamespaceName: "Standard", ResolvedReceiverType.FullyQualifiedName: "System.Exception" })
        {
            return false;
        }

        for(var scope = host.Scope; scope is not null; scope = scope.Parent)
        {
            if(scope is AssemblyScope assembly)
            {
                return assembly.Assembly.Kind == MistAssemblyKind.Standard;
            }
        }

        return false;
    }

    public static (IMistType ReturnType, ClrCatchAdapter? Adapter) Adapt(
        Method method, IMistType declared, Func<IMistType, IMistType>? task, TypeInterner interner)
    {
        if(!Is(method) || ResultTypes.Of(declared) is not { } result)
        {
            return (declared, null);
        }

        if(TaskResult.Of(Unaliased(result.Success)) is not { } completion)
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

    private static IMistType Unaliased(IMistType type)
    {
        return type is TypeAlias { AliasedType: ConstructedType aliased }
            && (type.FullyQualifiedName == WellKnownTypes.Task.FullyQualifiedName || type.FullyQualifiedName == WellKnownTypes.ValueTask.FullyQualifiedName)
            ? aliased
            : type;
    }
}