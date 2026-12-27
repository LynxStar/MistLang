using System.Collections.Immutable;

namespace Mist.Backends.CSharpTranspiler.Staged.Storage;

internal sealed record TaskStorage(CsType Type)
{
    private static readonly CsNamed Task = new("System.Threading.Tasks", "Task");

    public static TaskStorage Of(CsType result)
    {
        return new TaskStorage(result is CsVoid ? Task : new CsConstructed(Task, [result]));
    }

    public static CsExpression Combine(CsSignature method, CsExpression tasks)
    {
        var target = new CsMember(new CsTypeName(Task), method.Name);
        var call = new CsCall(target, [tasks]);
        if(method.Name == "WhenAny")
        {
            var extensions = new CsTypeName(new CsNamed("System.Threading.Tasks", "TaskExtensions"));
            return new CsCall(new CsMember(extensions, "Unwrap"), [call]);
        }

        if(method.Parameters[0] is not CsArray { Element: CsNamed } array || method.Result is not CsConstructed { Arguments: [CsArray result] } type)
        {
            return call;
        }

        var input = new CsLocal("pending", array, false);
        var values = new CsVariable(input);
        var wait = new CsEvaluate(Wait(new CsCall(target, [values])));
        var units = new CsNewArray(result.Element, new CsMember(values, "Length"));
        var work = new CsLambda([input], new CsBlock([wait, new CsReturn(units)]), true);
        return new CsCall(new CsNew(FunctionStorage.Choose([array], type, false).Type, [work]), [tasks]);
    }

    public static CsExpression Wait(CsExpression work)
    {
        return new CsAwait(work);
    }

    public static CsExpression Complete(CsExpression work)
    {
        var awaiter = new CsCall(new CsMember(work, "GetAwaiter"), []);
        return new CsCall(new CsMember(awaiter, "GetResult"), []);
    }

    public static CsExpression Start(CsLambda work)
    {
        return new CsCall(new CsMember(new CsTypeName(Task), "Run"), [work]);
    }
}

/// <summary>
/// A function type whose values may wait yields a task from every call, so each value of the type has one shape and a
/// call through it is spelled without knowing which function is behind it.
/// </summary>
internal sealed record FunctionStorage(CsType Type, bool Waits)
{
    public static FunctionStorage Choose(ImmutableArray<CsType> parameters, CsType result, bool waits)
    {
        var yielded = waits ? TaskStorage.Of(result).Type : result;
        var definition = new CsNamed("System", yielded is CsVoid ? "Action" : "Func");
        var arguments = yielded is CsVoid ? parameters : [.. parameters, yielded];
        return new FunctionStorage(arguments.IsEmpty ? definition : new CsConstructed(definition, arguments), waits);
    }

    public static CsCall Run(CsLambda work, CsType result, bool waits)
    {
        return new CsCall(new CsNew(Choose([], result, waits).Type, [work]), []);
    }

    public static CsExpression Call(CsExpression function, ImmutableArray<CsExpression> arguments)
    {
        return new CsCall(function, arguments);
    }
}

internal enum Held
{
    ByValue,
    ByReference,
    OnStackOnly,
}