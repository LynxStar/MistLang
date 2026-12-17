using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private abstract record LenderPlan
    {
        public sealed record Selection(SwitchExpression Choice, IReadOnlyDictionary<SwitchArm, LenderPlan> Arms) : LenderPlan;
        public sealed record Coalescing(CoalesceExpression Choice, LenderPlan Left, LenderPlan Right) : LenderPlan;
        public sealed record FieldProjection(MemberAccessExpression Access, IMistType Owner, IMistType FieldType, LenderPlan? Receiver) : LenderPlan;
        public sealed record Leaf(Expression Operand, bool HasLender, bool PatternBinding, LenderStorage? Storage) : LenderPlan;
    }

    private static LenderPlan? PlanLender(Expression source, bool stack = false, bool resumable = false)
    {
        var plans = new Dictionary<(Expression, HashSet<LocalVariable>), LenderPlan?>();
        return plan(source, []);

        LenderPlan? plan(Expression expression, HashSet<LocalVariable> bindings)
        {
            var operand = AsyncLoanOperand(expression);
            var key = (operand, bindings);
            if(!plans.TryGetValue(key, out var result))
            {
                result = planOperand(operand, bindings);
                plans.Add(key, result);
            }

            return result;
        }

        LenderPlan? planOperand(Expression operand, HashSet<LocalVariable> bindings)
        {
            if(UnitHoisting.Substitution(operand) is not null)
            {
                return null;
            }

            switch(operand)
            {
                case SwitchExpression choice:
                    var arms = new Dictionary<SwitchArm, LenderPlan>(ReferenceEqualityComparer.Instance);
                    var stableSubject = stack || HasAsyncPatternSource(choice);
                    foreach(var arm in PackTuplePatterns.Reached(choice.Arms))
                    {
                        var armBindings = stableSubject
                            ? new HashSet<LocalVariable>(bindings.Concat(LocationBindings(arm.Pattern, choice.Scrutinee, arm, held: false)
                                .Select(binding => binding.Local)))
                            : bindings;
                        if(plan(arm.Result, armBindings) is not { } result)
                        {
                            return null;
                        }

                        arms.Add(arm, result);
                    }

                    return arms.Count > 0 ? new LenderPlan.Selection(choice, arms) : null;
                case CoalesceExpression choice:
                    return (ReachedField(choice, readOnly: true) is null || SelectedField(AsyncLoanOperand(choice.Left)) is not null)
                        && plan(choice.Left, bindings) is { } left && plan(choice.Right, bindings) is { } right
                        ? new LenderPlan.Coalescing(choice, left, right) : null;
                case MemberAccessExpression access when SelectedField(access) is { } field:
                    if(TypeNameEmitter.IsReferenceKind(field.Owner))
                    {
                        return new LenderPlan.FieldProjection(access, field.Owner, field.Type, Receiver: null);
                    }

                    return plan(access.Receiver, bindings) is { } receiver && AcceptsOptionalLender(receiver, field.Owner)
                        ? new LenderPlan.FieldProjection(access, field.Owner, field.Type, receiver) : null;
                default:
                    var type = TypeNameEmitter.Closed(operand.Type);
                    var storage = LenderStorage.Of(operand, WritableField);
                    var lender = LendingConvention.Located(type)
                        && (storage is not null || PlanLocation(operand).MayHoldSource || AsyncLenderLocation(operand) is not null);
                    var patternBinding = storage is { RequiresSelection: false, Place.Root: LocalVariable binding }
                        && bindings.Contains(binding)
                        && (operand is not LocalReferenceExpression local
                            || StoredLocations.Of("", local.Local.Type, local.Type, local.IsNarrowed) is not null);
                    var optionalHandle = operand is LocalReferenceExpression { IsNarrowed: false } reference
                        && AsyncOptionalLoanName(reference.Local) is not null;
                    return !lender || patternBinding || optionalHandle || (stack
                        ? !NeedsWritableTemporary(operand)
                        : CanSupplyAsyncLocation(operand, type) || CanReplayAsyncLender(storage)
                            || (resumable && ResumableLocationRoot(operand) is not null))
                        ? new LenderPlan.Leaf(operand, lender, patternBinding, storage) : null;
            }
        }
    }

    internal static bool LendsReceiverBeforeAwait(Method method, Expression receiver, IReadOnlyList<Expression> arguments)
    {
        return arguments.Count > 0 && !method.Modifiers.IsStatic && CanRestoreAsyncPayload(TypeNameEmitter.Closed(receiver.Type))
            && !AsyncPromotion.EmitsAsync(method) && arguments.Any(ContainsAwait);
    }

    internal static bool IsSuspendingPlainSelection(Expression argument)
    {
        var source = AsyncLoanOperand(argument);
        return HasLenderSelection(source)
            && TypeNameEmitter.Closed(source.Type) is { } type && TypeNameEmitter.IsValueKind(type)
            && CanRestoreAsyncPayload(type) && MaySelectLender(source);
    }

    internal static bool MaySelectLender(Expression source)
    {
        return AsyncLoanOperand(source) switch
        {
            SwitchExpression choice => PackTuplePatterns.Reached(choice.Arms).Any(arm => MaySelectLender(arm.Result)),
            CoalesceExpression choice => MaySelectLender(choice.Left) || MaySelectLender(choice.Right),
            MemberAccessExpression access when SelectedField(access) is not null => true,
            var operand => LendingConvention.Located(TypeNameEmitter.Closed(operand.Type)) && PlanLocation(operand).MayHoldSource,
        };
    }

    private static LenderPlan? PlanResumablePayload(Expression source, IMistType payload, IReadOnlyList<Expression>? later = null)
    {
        return CanRestoreAsyncPayload(payload) && PlanLender(source, resumable: true) is { } plan
            && AcceptsOptionalLender(plan, payload) && (later is null || KeepsSelectedPayload(plan, payload, later))
            ? plan : null;
    }

    private static bool KeepsSelectedPayload(LenderPlan lender, IMistType payload, IReadOnlyList<Expression> later, bool optionalField = false)
    {
        return lender switch
        {
            LenderPlan.Selection choice => choice.Arms.Values.All(arm => KeepsSelectedPayload(arm, payload, later, optionalField)),
            LenderPlan.Coalescing choice => KeepsSelectedPayload(choice.Left, payload, later, optionalField)
                && KeepsSelectedPayload(choice.Right, payload, later, optionalField),
            LenderPlan.FieldProjection { Receiver: { } receiver } field => KeepsSelectedPayload(receiver, field.Owner, later,
                optionalField || OptionalUnion.InnerType(field.FieldType) is not null),
            LenderPlan.FieldProjection field => !optionalField && OptionalUnion.InnerType(field.FieldType) is null,
            LenderPlan.Leaf leaf => !leaf.HasLender || (!optionalField && !OptionalLeaf(leaf.Operand, payload))
                || (leaf.Storage is { RequiresSelection: false, Place.Root: LocalVariable local } && !UnitHoisting.MayExposeLocation(local, later)),
            _ => false,
        };
    }

    internal static bool HasLenderSelection(Expression source)
    {
        var operand = AsyncLoanOperand(source);
        return operand is SwitchExpression or CoalesceExpression || SelectedField(operand) is not null;
    }

    internal static (IMistType Owner, IMistType Type)? SelectedField(Expression source)
    {
        if(source is MemberAccessExpression
            {
                Member: FieldResult { Field.Modifiers.IsStatic: false } found, Receiver: var receiver,
            } access
            && (access.IsConditional || HasLenderSelection(receiver))
            && WritableField(found.Field, access, receiver))
        {
            var receiverType = Requirement.Unrefined(TypeNameEmitter.Closed(receiver.Type));
            var owner = access.IsConditional ? OptionalUnion.InnerType(receiverType) ?? receiverType : receiverType;
            var result = TypeNameEmitter.Closed(access.Type);
            var payload = OptionalUnion.InnerType(result) ?? result;
            if((TypeNameEmitter.IsValueKind(owner) || TypeNameEmitter.IsReferenceKind(owner)) && CanRestoreAsyncPayload(payload)
                && (!access.IsConditional || OptionalUnion.IsOptional(receiverType) || TypeNameEmitter.IsReferenceKind(owner)))
            {
                var field = TypeSubstitution.ForMember(owner as ConstructedType, found, interner: null, source: owner);
                return (owner, TypeNameEmitter.Closed(field.Apply(found.Field.Type, interner: null)));
            }
        }

        return null;
    }

    private static bool CanReplayAsyncLender(LenderStorage? storage)
    {
        return storage is { Element: not null }
            || (storage is { RequiresSelection: false, Place.Root: LocalVariable local }
                && (LocalNames.HasCell(local) || LocalNames.StablePatternLocation(local) is not null));
    }
}