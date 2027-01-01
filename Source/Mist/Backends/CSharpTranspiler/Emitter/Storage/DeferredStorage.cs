using Mist.ProgramModel.Model.Members;

namespace Mist.Backends.CSharpTranspiler.Emitter.Storage;

internal sealed record TaskStorage(CsType Type)
{
    private static readonly CsNamed Task = new("System.Threading.Tasks", "Task");

    public static TaskStorage Of(CsType result)
    {
        return new TaskStorage(result is CsVoid ? Task : new CsConstructed(Task, [result]));
    }

    public static CallAdaptation Adaptation(TaskCombiner combiner, CsSignature signature)
    {
        if(!signature.Static || signature.Parameters is not [CsArray tasks] || signature.Result is not { } result
            || !Representation.SameType(tasks.Element, signature.Owner))
        {
            return CallAdaptation.Direct;
        }

        var item = signature.Owner.RuntimeType switch
        {
            CsConstructed { Definition: var definition, Arguments: [var value] } when definition == Task => value,
            CsNamed named when named == Task => Representation.Stored(new CsVoid()),
            _ => null,
        };

        return combiner switch
        {
            TaskCombiner.Any when item is not null && Representation.SameType(result, signature.Owner) => CallAdaptation.UnwrapWinner,
            TaskCombiner.All when item is not null && Representation.SameType(result, Of(new CsArray(item)).Type) => CallAdaptation.CollectResults,
            _ => CallAdaptation.Direct,
        };
    }

    public static CsExpression Combine(CsSignature method, CsExpression tasks)
    {
        var target = new CsMember(new CsTypeName(Task), method.Name);
        var call = new CsCall(target, [tasks]);
        if(method.Adaptation == CallAdaptation.UnwrapWinner)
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

internal enum Held
{
    ByValue,
    ByReference,
    OnStackOnly,
}