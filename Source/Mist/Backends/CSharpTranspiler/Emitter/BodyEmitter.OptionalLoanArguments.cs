using Mist.Common.Diagnostics;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    internal static bool IsSuspendingOptionalSelection(Expression argument, IMistType target)
    {
        var source = AsyncLoanOperand(argument);
        return HasLenderSelection(source)
            && OptionalUnion.InnerType(TypeNameEmitter.Closed(target)) is { } payload && CanRestoreAsyncPayload(payload)
            && MaySelectLender(source);
    }

    private static string PrepareOptionalSelection(Expression argument, IMistType target,
        CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var payload = OptionalUnion.InnerType(TypeNameEmitter.Closed(target))!;
        using var patterns = LocalNames.EnterPatterns();
        if(PlanResumablePayload(argument, payload) is not { } plan)
        {
            RefuseSuspendedSelection(argument, diagnostics, "Evaluate the selector and later arguments in their original order, then borrow the lender in the selected branch");
            return "default";
        }

        var selected = TemporaryName();
        writer.Write($"var {selected} = ");
        EmitOptionalLocation(plan, payload, writer, diagnostics, resumable: true);
        writer.Append(";");
        writer.AppendLine();
        return StackOptionalLoan(selected, target, readOnly: false);
    }

    private static bool EmitDeferredOptionalLoans(IReadOnlyList<Expression> arguments, IReadOnlyList<Parameter>? parameters,
        IReadOnlyList<IMistType>? parameterTypes, Method? callee, int? flattened, (int Slot, IMistType Element)? collected,
        CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(suspendedOptionals is not { HasSharedStorage: true } plan || blockingAwaits || parameters is null)
        {
            return false;
        }

        var lastAwait = LastAwaitingArgument(arguments);
        if(lastAwait <= 0)
        {
            return false;
        }

        var slots = OptionalLoanOrder(parameters.Count, flattened ?? collected?.Slot, lastAwait, arguments.Count,
            index => arguments[index] is SpreadExpression,
            index => Unlocated(arguments[index]) is LocalReferenceExpression local && plan.IsSharedLoan(local));
        if(slots.Count == 0)
        {
            return false;
        }

        // The holder is fixed, so taking its native address after suspension moves no operand evaluation.
        var separator = "";
        foreach(var (index, start, count, named) in slots)
        {
            writer.Append(separator);
            separator = ", ";
            var parameter = parameters[index];
            var target = parameterTypes is not null && index < parameterTypes.Count ? parameterTypes[index] : parameter.Type;
            if(named)
            {
                if(BorrowMarker.Name(parameter, callee) is { } marker)
                {
                    writer.Append($"{marker}: default({BorrowMarker.Type}), ");
                }

                writer.Append($"{plan.ParameterName(callee, parameter, index)}: ");
            }

            if(index == flattened)
            {
                EmitFilledPack(arguments, start, count, target, writer, diagnostics);
            }
            else if(collected is var (collectionSlot, element) && index == collectionSlot)
            {
                writer.Append($"({TypeNameEmitter.Emit(target)})[");
                for(var i = 0; i < count; i++)
                {
                    Separate(i, writer);
                    EmitFilledArgument(arguments, start + i, null, element, writer, diagnostics, callee);
                }

                writer.Append("]");
            }
            else
            {
                writer.Append(named ? ArgumentKeywords.Passing(parameter, callee, target) : ArgumentKeywords.Prefix(parameter, callee, target));
                EmitFilledArgument(arguments, start, parameter, target, writer, diagnostics, callee);
            }
        }

        return true;
    }

    internal readonly record struct OptionalCallArgument(int Parameter, int Start, int Count, bool Named);

    internal static IReadOnlyList<OptionalCallArgument> OptionalLoanOrder(int parameterCount, int? packSlot, int lastAwait,
        int argumentCount, Func<int, bool> spreads, Func<int, bool> stableLoan)
    {
        var ordered = new List<OptionalCallArgument>();
        var deferred = new List<OptionalCallArgument>();
        var start = 0;
        var collectedCount = argumentCount - parameterCount + 1;
        for(var index = 0; index < parameterCount; index++)
        {
            if(index == packSlot)
            {
                ordered.Add(new OptionalCallArgument(index, start, collectedCount, deferred.Count > 0));
                start += collectedCount;
                continue;
            }

            if(start >= argumentCount)
            {
                break;
            }

            if(spreads(start))
            {
                return [];
            }

            if(start < lastAwait && stableLoan(start))
            {
                deferred.Add(new OptionalCallArgument(index, start, 1, Named: true));
            }
            else
            {
                ordered.Add(new OptionalCallArgument(index, start, 1, deferred.Count > 0));
            }

            start++;
        }

        if(deferred.Count == 0 || start != argumentCount)
        {
            return [];
        }

        ordered.AddRange(deferred);
        return ordered;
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