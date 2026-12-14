using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    [ThreadStatic]
    private static SuspendedOptionalPlan? suspendedOptionals;

    private static IDisposable? PlanSuspendedOptionals(Block body)
    {
        if(suspendedOptionals is not null)
        {
            return null;
        }

        var plan = new SuspendedOptionalPlan();
        var candidates = new Dictionary<LocalVariable, OptionalCandidate>();
        foreach(var (node, state) in BodyWalker.DescendantsAndSelf(body, new OptionalContext(null, null, blockingAwaits, 0), AwaitContext))
        {
            switch(node)
            {
                case LocalDeclarationStatement declaration:
                    var lease = StructLeases.Of(declaration.Local, LifetimeLowering.Active.Tiers, addressable: true, asynchronous: false);
                    declare(declaration.Local, state, lease == StructLease.AsDeclared);
                    if(declaration.Initializer is { } source
                        && (declaration.Local.IsRef || lease is StructLease.Location or StructLease.ReadonlyLocation))
                    {
                        Expose(source, state, permanent: true, candidate, declaration.Local.Type);
                    }

                    break;
                case TupleDeconstructionStatement tuple:
                    foreach(var target in tuple.Targets)
                    {
                        declare(target, state, ownStorage: true);
                    }

                    break;
                case LocalFunctionStatement function:
                    plan.Register(function);
                    register(function.Parameters, function.Body, state.Callable);
                    break;
                case LambdaExpression { Body: { } lambdaBody } lambda:
                    register(lambda.Parameters, lambdaBody, state.Callable);
                    break;
                case MemberAccessExpression { IsConditional: false, Receiver: LocalReferenceExpression memberReceiver }:
                    Require(memberReceiver, state, candidate);
                    break;
                case IndexExpression { Receiver: LocalReferenceExpression indexReceiver }:
                    Require(indexReceiver, state, candidate);
                    break;
                case InvocationExpression call:
                    ExposeArguments(call.Arguments, call.Parameters, state, CanHoldReference(call.Type), candidate);
                    break;
                case NewExpression creation:
                    ExposeArguments(creation.Arguments, creation.Constructor?.ParametersList, state, CanHoldReference(creation.Type), candidate);
                    break;
                case SwapExpression swap:
                    Expose(swap.Left, state, permanent: false, candidate);
                    Expose(swap.Right, state, permanent: false, candidate);
                    break;
                case ReplaceExpression replacement:
                    Expose(replacement.Slot, state, permanent: false, candidate);
                    break;
                case ReturnStatement { IsRef: true, Value: { } returned } returnedFrom:
                    Expose(returned, state, permanent: true, candidate, returnedFrom.TargetType);
                    break;
            }
        }

        foreach(var (local, entry) in candidates)
        {
            if(!entry.Locations.Any(location => location.Site.Awaits == true))
            {
                continue;
            }

            var parameter = !entry.OwnStorage && !local.IsRef && !DropInsertion.ReleasesInstalled(local.Type)
                && (local.Parameter is { } input ? ArgumentKeywords.For(input).Length == 0 : entry.IsInput);
            if(entry.OwnStorage || parameter)
            {
                plan.Add(local, entry, parameter ? entry.Home ?? body : entry.Home, parameter);
            }
        }

        suspendedOptionals = plan;
        return new SuspendedOptionalScope();

        OptionalCandidate candidate(LocalVariable local)
        {
            if(!candidates.TryGetValue(local, out var entry))
            {
                entry = new OptionalCandidate();
                candidates.Add(local, entry);
            }

            return entry;
        }

        void declare(LocalVariable local, OptionalContext state, bool ownStorage)
        {
            var entry = candidate(local);
            entry.Callable = state.Callable;
            entry.OwnStorage = ownStorage && !local.IsRef;
        }

        void register(IEnumerable<LocalVariable> parameters, Block home, int callable)
        {
            foreach(var parameter in parameters)
            {
                var entry = candidate(parameter);
                entry.Home = home;
                entry.IsInput = true;
                entry.Callable = callable;
            }
        }
    }

    private static OptionalContext AwaitContext(object node, OptionalContext context)
    {
        if(node is Statement statement && context.Frame is { Statement: null } frame)
        {
            context = context with { Frame = frame with { Statement = statement } };
        }

        return node switch
        {
            LambdaExpression lambda => context with { Awaits = null, Blocks = TaskResult.Of(ResultTypeOf(lambda)) is null, Callable = context.Callable + 1 },
            LocalFunctionStatement or AsyncBlockExpression or AsyncExpression { IsLift: true }
                => context with { Awaits = null, Blocks = false, Callable = context.Callable + 1 },
            Block block => context with { Frame = new OptionalFrame(block, null), Awaits = null },
            Statement => context with { Awaits = LocationCanSuspend(node, context.Blocks) },
            Expression when context.Awaits is null => context with { Awaits = LocationCanSuspend(node, context.Blocks) },
            _ => context,
        };
    }

    private static bool LocationCanSuspend(object? node, bool blocks)
    {
        return !blocks && node is not null && ContainsAwait(node);
    }

    private static void Require(LocalReferenceExpression receiver, OptionalContext state, Func<LocalVariable, OptionalCandidate> candidate)
    {
        if(HoldsValue(receiver) && !SlotBases.Copies(receiver) && IsWritten(TypeNameEmitter.Closed(receiver.Type)))
        {
            candidate(receiver.Local).Locations.Add((receiver, state));
        }
    }

    private static bool CanHoldReference(IMistType type)
    {
        return Requirement.Unrefined(TypeNameEmitter.Closed(type)) is StructType { IsRef: true }
            or ConstructedType { Definition: StructType { IsRef: true } };
    }

    private static void ExposeArguments(
        IReadOnlyList<Expression> arguments, IReadOnlyList<Parameter>? parameters, OptionalContext state, bool permanent,
        Func<LocalVariable, OptionalCandidate> candidate)
    {
        for(var i = 0; parameters is not null && i < arguments.Count; i++)
        {
            var slot = ValuePack.SlotOf(parameters, arguments.Count, i);
            if(slot < parameters.Count && ArgumentKeywords.For(parameters[slot]).Length != 0)
            {
                Expose(arguments[i], state, permanent, candidate, parameters[slot].Type);
            }
        }
    }

    private static void Expose(Expression expression, OptionalContext state, bool permanent,
        Func<LocalVariable, OptionalCandidate> candidate, IMistType? target = null)
    {
        foreach(var operand in Operands.Selected(expression))
        {
            var root = Unlocated(operand);
            var source = root;
            while(source is MemberAccessExpression { Member: FieldResult { Field.Modifiers.IsStatic: false } } field)
            {
                source = Unlocated(field.Receiver);
            }

            if(permanent && source is InvocationExpression { Signature.Modifiers.IsRef: true } call)
            {
                ExposeArguments(call.Arguments, call.Parameters, state, permanent, candidate);
                if(Operands.ReceiverOf(call) is { } receiver)
                {
                    Expose(receiver, state, permanent, candidate);
                }
            }
            else if(source is LocalReferenceExpression local && OptionalUnion.IsOptional(TypeNameEmitter.Closed(local.Local.Type)))
            {
                var entry = candidate(local.Local);
                entry.HasAlias |= permanent;
                if(!local.IsNarrowed || (ReferenceEquals(source, root) && target is not null && SameLocationType(local.Local.Type, target)))
                {
                    entry.Loans.Add((local, state));
                }
            }
        }
    }

    private sealed record OptionalFrame(Block Block, Statement? Statement);

    private readonly record struct OptionalContext(OptionalFrame? Frame, bool? Awaits, bool Blocks, int Callable);

    private sealed class OptionalCandidate
    {
        public Block? Home { get; set; }

        public bool OwnStorage { get; set; }

        public bool HasAlias { get; set; }

        public bool IsInput { get; set; }

        public int Callable { get; set; }

        public List<(LocalReferenceExpression Reference, OptionalContext Site)> Locations { get; } = [];

        public List<(LocalReferenceExpression Reference, OptionalContext Site)> Loans { get; } = [];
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
        return suspendedOptionals?.StorageName(local) is not null;
    }

    private static string? OptionalStorageName(LocalVariable local)
    {
        return suspendedOptionals?.StorageName(local);
    }

    private static string? OptionalLoan(LocalReferenceExpression reference)
    {
        return suspendedOptionals?.Loan(reference);
    }

    internal static string LocalSlot(LocalVariable local)
    {
        return OptionalStorageName(local) is { } storage ? $"{storage}.Optional" : LocalNames.Of(local);
    }

    private static string? SuspendedStorageType(LocalVariable local)
    {
        return HasSuspendedStorage(local) ? OptionalStorageType(local) : null;
    }

    private static string OptionalStorageType(LocalVariable local)
    {
        var payload = TypeNameEmitter.Emit(OptionalUnion.InnerType(TypeNameEmitter.Closed(local.Type))!);
        return suspendedOptionals!.UsesSharedStorage(local) ? NullableLocations.SharedStorage(payload) : NullableLocations.Storage(payload);
    }
}