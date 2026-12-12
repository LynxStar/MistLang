using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private static bool EmitDeferredOptionalLoans(IReadOnlyList<Expression> arguments, IReadOnlyList<Parameter>? parameters,
        IReadOnlyList<IMistType>? parameterTypes, Method? callee, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(suspendedOptionals is not { HasSharedStorage: true } plan || blockingAwaits || callee is null || parameters is null
            || arguments.Count < 2 || arguments.Count > parameters.Count || arguments.Any(argument => argument is SpreadExpression))
        {
            return false;
        }

        var lastAwait = LastAwaitingArgument(arguments);
        if(lastAwait <= 0)
        {
            return false;
        }

        var deferred = new List<int>();
        for(var i = 0; i < lastAwait; i++)
        {
            if(Unlocated(arguments[i]) is LocalReferenceExpression local && plan.IsSharedLoan(local))
            {
                deferred.Add(i);
            }
        }

        if(deferred.Count == 0)
        {
            return false;
        }

        // The holder is fixed, so taking its native address after suspension moves no operand evaluation.
        var firstDeferred = deferred[0];
        var order = Enumerable.Range(0, arguments.Count).Except(deferred).Concat(deferred);
        var separator = "";
        foreach(var i in order)
        {
            writer.Append(separator);
            separator = ", ";
            if(i >= firstDeferred)
            {
                writer.Append($"{plan.ParameterName(callee, parameters[i], i)}: ");
            }

            writer.Append(ArgumentKeywords.For(parameters[i]));
            EmitArgument(arguments[i], parameters[i], parameterTypes is not null && i < parameterTypes.Count ? parameterTypes[i] : null,
                writer, diagnostics, callee);
        }

        return true;
    }

    private static int LastAwaitingArgument(IReadOnlyList<Expression> arguments)
    {
        for(var i = arguments.Count - 1; i > 0; i--)
        {
            if(ContainsAwait(arguments[i]))
            {
                return i;
            }
        }

        return -1;
    }
}