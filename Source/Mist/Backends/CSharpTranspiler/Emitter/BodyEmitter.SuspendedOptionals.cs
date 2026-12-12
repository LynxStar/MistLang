using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    [ThreadStatic]
    private static HashSet<LocalVariable>? suspendedOptionals;

    private static IDisposable? PlanSuspendedOptionals(Block body)
    {
        if(suspendedOptionals is not null)
        {
            return null;
        }

        var needed = new HashSet<LocalVariable>();
        var declared = new Dictionary<LocalVariable, StructLease>();
        var exposed = new HashSet<LocalVariable>();

        foreach(var (node, state) in BodyWalker.DescendantsAndSelf(body, (Awaits: (bool?)null, Blocks: blockingAwaits), AwaitContext))
        {
            switch(node)
            {
                case LocalDeclarationStatement declaration:
                    var lease = StructLeases.Of(declaration.Local, LifetimeLowering.Active.Tiers, addressable: true, asynchronous: false);
                    if(declaration.Initializer is { } source
                        && (declaration.Local.IsRef || lease is StructLease.Location or StructLease.ReadonlyLocation))
                    {
                        Expose(source, exposed);
                    }

                    declared[declaration.Local] = lease;
                    break;
                case MemberAccessExpression { IsConditional: false, Receiver: LocalReferenceExpression memberReceiver } when state.Awaits == true:
                    Require(memberReceiver, needed);
                    break;
                case IndexExpression { Receiver: LocalReferenceExpression indexReceiver } when state.Awaits == true:
                    Require(indexReceiver, needed);
                    break;
                case InvocationExpression call:
                    ExposeArguments(call.Arguments, call.Parameters, exposed);
                    break;
                case NewExpression creation:
                    ExposeArguments(creation.Arguments, creation.Constructor?.ParametersList, exposed);
                    break;
                case SwapExpression swap:
                    Expose(swap.Left, exposed);
                    Expose(swap.Right, exposed);
                    break;
                case ReplaceExpression replacement:
                    Expose(replacement.Slot, exposed);
                    break;
                case ReturnStatement { IsRef: true, Value: { } returned }:
                    Expose(returned, exposed);
                    break;
            }
        }

        _ = needed.RemoveWhere(local => local.IsRef || !declared.TryGetValue(local, out var lease) || lease != StructLease.AsDeclared);
        // A whole-optional loan requires a location of the original Nullable<T> type.
        needed.ExceptWith(exposed);
        suspendedOptionals = needed;
        return new SuspendedOptionalScope();
    }

    private static (bool? Awaits, bool Blocks) AwaitContext(object node, (bool? Awaits, bool Blocks) context)
    {
        return node switch
        {
            LambdaExpression lambda => (null, TaskResult.Of(ResultTypeOf(lambda)) is null),
            LocalFunctionStatement or AsyncExpression { IsLift: true } => (null, false),
            Block => (null, context.Blocks),
            Expression when context.Awaits is null => (!context.Blocks && ContainsAwait(node), context.Blocks),
            _ => context,
        };
    }

    private static void Require(LocalReferenceExpression receiver, HashSet<LocalVariable> needed)
    {
        if(HoldsValue(receiver) && !SlotBases.Copies(receiver) && IsWritten(TypeNameEmitter.Closed(receiver.Type)))
        {
            _ = needed.Add(receiver.Local);
        }
    }

    private static void ExposeArguments(IReadOnlyList<Expression> arguments, IReadOnlyList<Parameter>? parameters, HashSet<LocalVariable> exposed)
    {
        for(var i = 0; parameters is not null && i < arguments.Count && i < parameters.Count; i++)
        {
            if(ArgumentKeywords.For(parameters[i]).Length != 0)
            {
                Expose(arguments[i], exposed);
            }
        }
    }

    private static void Expose(Expression expression, HashSet<LocalVariable> exposed)
    {
        foreach(var operand in Operands.Selected(expression))
        {
            if(Unlocated(operand) is LocalReferenceExpression { IsNarrowed: false } local)
            {
                _ = exposed.Add(local.Local);
            }
        }
    }

    private sealed class SuspendedOptionalScope : IDisposable
    {
        public void Dispose()
        {
            suspendedOptionals = null;
        }
    }

    internal static bool HasSuspendedStorage(LocalVariable local)
    {
        return suspendedOptionals?.Contains(local) == true;
    }

    internal static string LocalSlot(LocalVariable local)
    {
        var name = LocalNames.Of(local);
        return HasSuspendedStorage(local) ? $"{name}.Optional" : name;
    }

    private static string? SuspendedStorageType(LocalVariable local)
    {
        return HasSuspendedStorage(local) && OptionalUnion.InnerType(TypeNameEmitter.Closed(local.Type)) is { } payload
            ? NullableLocations.Storage(TypeNameEmitter.Emit(payload))
            : null;
    }
}