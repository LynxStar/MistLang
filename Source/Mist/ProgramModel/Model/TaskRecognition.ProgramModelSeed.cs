using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Model;

internal interface ITaskDropFacts
{
    IMethod? Called(IFailureValue expression);

    IMistType? OwnerOf(IMethod method);

    IFailureValue? Callee(IFailureValue call);

    IFailureValue? AccessedOn(IFailureValue callee);
}

internal static class TaskRecognition
{
    public static IMistType Yielded(IMistType returned, bool isAsync)
    {
        return isAsync ? ResultOf(returned) ?? returned : returned;
    }

    public static IMistType? ResultOf(IMistType subject)
    {
        return subject is IConstructedType { TypeArguments.Count: 1 } constructed && IsFamily(constructed.Definition.FullyQualifiedName)
            ? constructed.TypeArguments[0]
            : null;
    }

    public static IMistType Unaliased(IMistType subject)
    {
        return subject is ITypeAlias { AliasedType: IConstructedType aliased, FullyQualifiedName: "Standard.Task" or "Standard.ValueTask" }
            ? aliased
            : subject;
    }

    public static bool IsTask(IMistType subject)
    {
        return ResultOf(subject) is not null;
    }

    public static bool IsValueTask(IMistType subject)
    {
        return subject is IConstructedType { TypeArguments.Count: 1, Definition.FullyQualifiedName: "Standard.ValueTask<>" };
    }

    public static bool Awaits(IMistType subject)
    {
        return IsTask(subject) || (IndexerWalk.Unwrapped(subject) is IUnionType union && union.Constituents.Any(Awaits));
    }

    public static bool IsDrop(IMethod method, IMistType? owner)
    {
        return method is { Name: "Drop", Parameters.Count: 0, Modifiers.IsIntrinsic: true }
            && owner is not null && IsFamily(owner.FullyQualifiedName);
    }

    public static IFailureValue? Dropped(IFailureValue expression, ITaskDropFacts facts)
    {
        return facts.Called(expression) is { } method && IsDrop(method, facts.OwnerOf(method)) && facts.Callee(expression) is { } callee
            ? facts.AccessedOn(callee)
            : null;
    }

    private static bool IsFamily(string name)
    {
        return name is "Standard.Task<>" or "Standard.ValueTask<>";
    }
}