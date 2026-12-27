using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.Backends.CSharpTranspiler.Staged.Storage;

namespace Mist.Backends.CSharpTranspiler.Staged.Tree;

internal sealed partial class TreeBuilder
{
    private static CsBlock CompleteLoop(CsBlock body)
    {
        var error = new CsLocal("error", new CsNamed("System", "Exception"), false);
        var dispatch = new CsNamed("System.Runtime.ExceptionServices", "ExceptionDispatchInfo");
        var failure = new CsLocal("failure", dispatch, false);
        var saved = new CsVariable(failure);
        var capture = new CsCall(new CsMember(new CsTypeName(dispatch), "Capture"), [new CsVariable(error)]);
        var attempt = new CsCatch(body, error, new CsBlock([new CsAssign(saved, capture)]));
        var rethrow = new CsEvaluate(new CsCall(new CsMember(saved, "Throw"), []));
        return new CsBlock([new CsDeclarationStatement(failure, new CsDefault(dispatch)),
            new CsWhile(new CsLiteral(true, BooleanType), new CsBlock([attempt])),
            new CsIf(new CsNotNull(saved), new CsBlock([rethrow]), null)]);
    }

    private CsExpression Catch(Attempt attempt)
    {
        if(representation.Analysis.WaitingFunctions.Contains(attempt.Function.Type))
        {
            throw new UnsupportedConstructException("catch of a function that waits");
        }

        var storage = representation.Types[attempt.Type];
        var error = new CsLocal("error", new CsNamed("System", "Exception"), false);
        CsBlock result(bool success, CsExpression value)
        {
            var tag = new CsLiteral(success, BooleanType);
            return new CsBlock([new CsReturn(new CsNew(storage, [tag, new CsDefault(TextType), value]))]);
        }

        var call = FunctionStorage.Call(Value(attempt.Function), [.. attempt.Arguments.Select(Value)]);
        var guarded = new CsCatch(result(true, call), error, result(false, new CsVariable(error)));
        var work = new CsLambda([], new CsBlock([guarded]), false);
        return new CsCall(new CsNew(FunctionStorage.Choose([], storage, false).Type, [work]), []);
    }
}