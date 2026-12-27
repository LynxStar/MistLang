using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.Backends.CSharpTranspiler.Staged.Storage;
using Mist.ProgramModel.Construction.Binding;

namespace Mist.Backends.CSharpTranspiler.Staged.Tree;

internal sealed partial class TreeBuilder
{
    private CsExpression Catch(Attempt attempt)
    {
        var type = attempt.Awaits ? TypeClasses.Awaited(attempt.Type)! : attempt.Type;
        var storage = representation.Types[type];
        var waits = representation.Analysis.WaitingFunctions.Contains(attempt.Function.Type);
        var error = new CsLocal("error", new CsNamed("System", "Exception"), false);
        CsBlock result(bool success, CsExpression value)
        {
            var tag = new CsLiteral(success, BooleanType);
            return new CsBlock([new CsReturn(new CsNew(storage, [tag, new CsDefault(TextType), value]))]);
        }

        CsExpression call = FunctionStorage.Call(Value(attempt.Function), [.. attempt.Arguments.Select(Value)]);
        if(waits)
        {
            call = TaskStorage.Wait(call);
        }

        if(attempt.Awaits)
        {
            call = TaskStorage.Wait(call);
        }

        var success = representation.Types[ResultTypes.Of(type)!.Success] is CsVoid
            ? new CsBlock([new CsEvaluate(call), .. result(true, new CsDefault(ObjectType)).Statements])
            : result(true, call);
        var guarded = new CsCatch(success, error, result(false, new CsVariable(error)));
        var work = new CsLambda([], new CsBlock([guarded]), waits || attempt.Awaits);
        return new CsCall(new CsNew(FunctionStorage.Choose([], representation.Types[attempt.Type], waits).Type, [work]), []);
    }
}