using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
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
    private static void EmitRefRebind(RefRebindStatement rebind, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(rebind.Local is not { } local || LocalNames.AliasWasRefused(local))
        {
            return;
        }

        using var bound = BindAtStatement(rebind.Source, writer, diagnostics);
        using var hoisted = EmitHoisted(UnitHoisting.Plan(rebind.Source, location: true, readOnly: local.IsReadonly), writer, diagnostics);
        using var throughBase = LocatingThroughBase(rebind.Source);
        var name = LocalNames.Identifier(local);
        var flag = ConstructionLowering.FlagOf(local);
        var reference = flag is not null ? ConstructionReferenceCall(rebind.Source) : null;
        var pairedLocation = flag is not null && reference is null ? AliasTransfer(rebind.Source, local.IsReadonly, diagnostics) : null;
        var result = reference is not null || pairedLocation is not null ? TemporaryName() : null;
        if(result is not null)
        {
            writer.WriteLine($"var {result} = {ConstructionLowering.Runtime()}.Call.Create();");
        }

        writer.Write($"{name} = ref ");
        if(reference is not null && result is not null)
        {
            EmitConstructionReferenceCall(reference, result, writer, diagnostics);
        }
        else if(pairedLocation is not null)
        {
            writer.Append(pairedLocation(result!));
        }
        else
        {
            EmitExpression(rebind.Source, writer, diagnostics);
        }

        writer.Append(";");
        writer.AppendLine();
        if(flag is not null)
        {
            var source = result is null
                ? ConstructionFlag(LocationOperand(rebind.Source), RenderLocation(rebind.Source, diagnostics))
                : $"{result}.ResultReference";
            writer.WriteLine($"{flag} = ref {source ?? $"{ConstructionLowering.Runtime()}.Call.Create().ResultReference"};");
        }
    }

    private static bool EmitResumedRef(LocalDeclarationStatement declaration, IReadOnlyList<Statement>? following,
        DiagnosticBag diagnostics)
    {
        var local = declaration.Local;
        var hasRebind = following is not null && HasRebind(following, local);
        var resume = hasRebind ? RefReadsResumed(following!, local) : null;
        if(resume?.Rebind is { } crossing)
        {
            LocalNames.RefusedAlias(local);
            diagnostics.ReportAtNodeTyped(BackendDiagnostics.LentLocationInAsync, crossing.Node, null,
                new NameValue(local.Name), new EnumValue("it is rebound and used across an await"));
            return true;
        }

        var lender = StructLeases.ResumableLender(declaration.Initializer, LifetimeLowering.Active.Tiers);
        var reason = RefReplayRefusal(lender, local, following, native: hasRebind);
        if(reason is null)
        {
            if(!hasRebind)
            {
                LocalNames.BindLocationAlias(local, lender!);
                return true;
            }

            if(resume is not null && PlanRefReplay(resume, local, lender!))
            {
                return false;
            }

            reason = "its replay would need to choose between the original and rebound locations at the same use";
        }

        if((local.DeclarationNode ?? declaration.Initializer?.Node) is { } at)
        {
            LocalNames.RefusedAlias(local);
            diagnostics.ReportAtNodeTyped(BackendDiagnostics.LentLocationInAsync, at, null,
                new NameValue(local.Name), new EnumValue(reason));
        }

        return true;
    }

    internal static void RefuseSuspendedWrite(Expression expression, DiagnosticBag diagnostics, bool lowered = false)
    {
        var (target, value) = expression switch
        {
            AssignmentExpression assignment => (assignment.Target, assignment.Value),
            CompoundAssignmentExpression compound => (compound.Target, compound.Value),
            InvocationExpression call when Operands.ReceiverOf(call) is { } receiver && UnknownPlaceRelays.Within(receiver) is not null => (receiver, call.Arguments.FirstOrDefault(ContainsAwait)),
            _ => (expression, null),
        };
        if(value is not null && !blockingAwaits && ContainsAwait(value) && UnknownPlaceRelays.Within(target) is { MemberName: var relayed })
        {
            diagnostics.ReportAtNodeTyped(BackendDiagnostics.LentLocationInAsync, target.Node, null,
                new NameValue(relayed), new EnumValue("its receiver is closed with 'unknown' and a value the write takes awaits; store that value in a local first"));
            return;
        }

        if(value is null || blockingAwaits || UnitHoisting.WrittenLocation(target) is not { } written || UnitHoisting.IsRefused(written.Location))
        {
            return;
        }

        var operatorAwaits = expression is CompoundAssignmentExpression && CompletesPromoted(expression);
        if(operatorAwaits || (ContainsAwait(value) && (UnitHoisting.AwaitsInPlace(value, lowered ? UnitHoisting.Plan(value).Steps : null)
            || !UnitHoisting.OnlyNamesPlace(written.Location, value))))
        {
            RefuseLateLocation(written, diagnostics);
        }
    }

    internal static void RefuseSuspendedReceiver(Expression expression, DiagnosticBag diagnostics)
    {
        var (receiver, arguments) = expression switch
        {
            InvocationExpression { Receiver: MemberAccessExpression { IsConditional: false, Receiver: var called }, Method: { DeclaringBlock: null, Modifiers.IsStatic: false } } call
                => (called, call.Arguments),
            IndexExpression read => (read.Receiver, [read.Index]),
            AssignmentExpression { Target: IndexExpression { Indexer.Modifiers.IsRef: false } written } => (written.Receiver, [written.Index]),
            CompoundAssignmentExpression { Target: IndexExpression { Indexer.Modifiers.IsRef: false } written } => (written.Receiver, [written.Index]),
            _ => default((Expression?, IReadOnlyList<Expression>)),
        };
        if(!blockingAwaits && receiver is not null && IsWritableStruct(receiver.Type) && ReturnedStorage(receiver) is { } returned
            && arguments.Any(argument => UnitHoisting.AwaitsInPlace(argument)))
        {
            RefuseLateLocation(new UnitHoisting.LateLocation(returned, IsWritten: false), diagnostics);
        }
    }

    // C# carries a receiver a call returned by reference over an await as a copy, and only where its struct is readonly.
    private static bool IsWritableStruct(IMistType type)
    {
        return Requirement.Unrefined(TypeNameEmitter.Closed(type)) switch
        {
            IQualifiedType qualified => IsWritableStruct(qualified.ReferentType),
            ConstructedType { Definition: StructType definition } => !definition.IsReadonly,
            StructType declared => !declared.IsReadonly,
            TypeParameter parameter => !TypeNameEmitter.IsHeldByReference(parameter),
            _ => false,
        };
    }

    private static Expression? ReturnedStorage(Expression holder)
    {
        return UnitHoisting.Substitution(holder) is not null || UnitHoisting.IsRefused(holder) || TypeNameEmitter.IsHeldByReference(TypeNameEmitter.Closed(holder.Type)) ? null
            : ReturnsLocation(holder) ? holder
            : holder is MemberAccessExpression { IsConditional: false, Member: FieldResult { Field.Modifiers.IsStatic: false } } read ? ReturnedStorage(read.Receiver)
            : null;
    }

    private static void RefuseSuspendedArgument(Expression expression, DiagnosticBag diagnostics)
    {
        if(!blockingAwaits && UnitHoisting.LentBeforeAwait(expression) is { } lent && !UnitHoisting.IsRefused(lent.Location))
        {
            RefuseLateLocation(lent, diagnostics);
        }
    }

    private static void RefuseLateLocation(UnitHoisting.LateLocation late, DiagnosticBag diagnostics)
    {
        diagnostics.ReportAtNodeTyped(BackendDiagnostics.LentLocationInAsync, late.Location.Node, null, new NameValue(late.Name),
            new EnumValue($"{(late.IsWritten ? "the value written through the reference it returns" : "an argument evaluated after it")} awaits; store that value in a local first"));
    }

    private static bool HasRebind(IEnumerable<object> following, LocalVariable local)
    {
        return following.SelectMany(BodyWalker.DescendantsAndSelf).OfType<RefRebindStatement>()
            .Any(rebind => ReferenceEquals(rebind.Local, local));
    }

    private static void EmitRefReplays(Statement statement, CSharpWriter writer, bool after = false)
    {
        foreach(var (alias, lender) in LocalNames.RefReplays(statement, after))
        {
            writer.WriteLine($"{LocalNames.Identifier(alias)} = ref {LocalSlot(lender)};");
            if(ConstructionLowering.FlagOf(alias) is { } aliasState && ConstructionLowering.FlagOf(lender) is { } lenderState)
            {
                writer.WriteLine($"{aliasState} = ref {lenderState};");
            }
        }
    }

    private static string? RefReplayRefusal(LocalVariable? lender, LocalVariable local, IReadOnlyList<Statement>? following, bool native)
    {
        if(lender is null)
        {
            return "its lender must be a directly named, unnarrowed, non-stack-only value local with its own storage, not a lease, ref alias, parameter or other indirect location";
        }

        if(!SameLocationType(local.Type, lender.Type))
        {
            return "the alias and lender require different storage types";
        }

        if(following is null)
        {
            return "its remaining scope cannot be replayed";
        }

        var refusal = ReplayRefusal(following, local, includePatternExits: native);
        if(refusal is not null)
        {
            return refusal;
        }

        return local.IsReadonly && !native
            ? following.SelectMany(BodyWalker.DescendantsAndSelf).Select(node => ReadonlyUseRefusal(node, local)).FirstOrDefault(reason => reason is not null)
            : null;
    }

    internal static string? ReadonlyUseRefusal(object node, LocalVariable local)
    {
        const string qualification = "it is used where replay cannot retain the readonly qualification of its storage";
        const string implicitReceiver = "replay of a readonly ref used as a value-type pattern or iteration receiver is not supported";
        const string locationArgument = "replay of a readonly ref passed by location is not supported";
        return node switch
        {
            IsPatternExpression test when ReadonlyValueReceiver(test.Scrutinee, local) => implicitReceiver,
            SwitchExpression selection when ReadonlyValueReceiver(selection.Scrutinee, local) => implicitReceiver,
            ForEachStatement loop when ReadonlyValueReceiver(loop.Collection, local) => implicitReceiver,
            MemberAccessExpression { Member: not FieldResult, Receiver: var receiver } when ReadonlyValueReceiver(receiver, local) => qualification,
            ExtensionPropertyAccessExpression property when ReadonlyValueReceiver(property.Receiver, local) => qualification,
            IndexExpression index when ReadonlyValueReceiver(index.Receiver, local) => qualification,
            CloneExpression clone when ReadonlyValueReceiver(clone.Source, local) => qualification,
            AssignmentExpression assignment when RefStorage(assignment.Target, local) => qualification,
            CompoundAssignmentExpression compound when RefStorage(compound.Target, local) => qualification,
            ReplaceExpression replace when RefStorage(replace.Slot, local) => qualification,
            SwapExpression swap when RefStorage(swap.Left, local) || RefStorage(swap.Right, local) => qualification,
            InvocationExpression call when RefArgumentsUse(call.Arguments, call.Signature, call.ParameterTypes, local) => locationArgument,
            NewExpression creation when RefArgumentsUse(creation.Arguments, creation.Constructor, creation.ParameterTypes, local) => locationArgument,
            LocalDeclarationStatement { Local: { IsRef: true, IsReadonly: false }, Initializer: { } initializer }
                when RefStorage(initializer, local) => qualification,
            ReturnStatement { IsRef: true, Value: { } value } when RefStorage(value, local) => qualification,
            _ => null,
        };
    }

    private static bool ReadonlyValueReceiver(Expression receiver, LocalVariable local)
    {
        return !TypeNameEmitter.IsReferenceKind(receiver.Type) && RefStorage(receiver, local);
    }

    private static bool RefStorage(Expression expression, LocalVariable local)
    {
        return expression switch
        {
            LocalReferenceExpression reference => ReferenceEquals(reference.Local, local),
            MemberAccessExpression { Receiver: var receiver } when !TypeNameEmitter.IsReferenceKind(receiver.Type)
                => RefStorage(receiver, local),
            IndexExpression index when !TypeNameEmitter.IsReferenceKind(index.Receiver.Type) => RefStorage(index.Receiver, local),
            TupleLiteralExpression tuple => tuple.Elements.Any(element => RefStorage(element, local)),
            _ => false,
        };
    }

    private static bool RefArgumentsUse(IReadOnlyList<Expression> arguments, Method? method,
        IReadOnlyList<IMistType>? targets, LocalVariable local)
    {
        if(method is null)
        {
            return false;
        }

        var declaration = AsyncPromotion.Declaration(method);
        var parameters = declaration.ParametersList;
        for(var index = 0; index < arguments.Count; index++)
        {
            var slot = ValuePack.SlotOf(parameters, arguments.Count, index);
            var source = LocationOperand(arguments[index]);
            if(slot >= parameters.Count || !RefStorage(source, local))
            {
                continue;
            }

            var parameter = parameters[slot];
            var target = targets is not null && slot < targets.Count ? targets[slot] : null;
            if(ArgumentKeywords.BorrowsByRef(parameter, method)
                ? PlanArgument(arguments, index, target).KindFor(source, readOnly: false) != LocationKind.Temporary
                : AsyncLentLocations.PassesLocation(declaration, parameter))
            {
                return true;
            }
        }

        return false;
    }

    internal static IEnumerable<Expression> EvaluatedAwaits(object body)
    {
        return AsyncCallGraph.OwnNodes(body).Select(node => EvaluatedAwait(node, awaitsConditionalTasks: true)).OfType<Expression>();
    }

    internal static Expression? EvaluatedAwait(object node, bool awaitsConditionalTasks)
    {
        return node switch
        {
            Expression expression when CompletesPromoted(expression) || TaskResult.Dropped(expression) is not null => expression,
            ExpressionStatement { Expression: var call } when awaitsConditionalTasks && DropInsertion.CompletesConditionalTaskImmediately(call) => call,
            _ => null,
        };
    }

    internal static Dictionary<object, object> DeferredAwaits(IEnumerable<object> nodes)
    {
        var scopes = new Dictionary<object, object>(ReferenceEqualityComparer.Instance);
        foreach(var node in nodes)
        {
            if(node is Block block)
            {
                for(var index = 0; index < block.Statements.Count; index++)
                {
                    if(AwaitsAtExit(block.Statements, index, out _))
                    {
                        scopes[block.Statements[index]] = block;
                    }
                }
            }
            else if(node is ForStatement { Initializer: LocalDeclarationStatement declaration } loop
                && TaskResult.Awaits(declaration.Local.Type)
                && DropInsertion.ReleaseOf(declaration, LifetimeLowering.Active) is not LifetimeRelease.None)
            {
                scopes[declaration] = loop;
            }
        }

        return scopes;
    }

    private static bool UsesRef(FlowStep step, LocalVariable local)
    {
        if(step.Node is NewExpression creation)
        {
            return step.Kind == (creation.Initializer.Count > 0 ? FlowStepKind.Run : FlowStepKind.Evaluate)
                && RefArgumentsUse(creation.Arguments, creation.Constructor, creation.ParameterTypes, local);
        }

        if(step.Kind != FlowStepKind.Evaluate)
        {
            return false;
        }

        // A reference passed by location is consumed at the operation, after its other operands have run.
        return step.Node switch
        {
            LocalReferenceExpression reference => ReferenceEquals(reference.Local, local),
            AssignmentExpression assignment => RefStorage(assignment.Target, local),
            CompoundAssignmentExpression compound => RefStorage(compound.Target, local),
            ReplaceExpression replace => RefStorage(replace.Slot, local),
            SwapExpression swap => RefStorage(swap.Left, local) || RefStorage(swap.Right, local),
            InvocationExpression call => RefArgumentsUse(call.Arguments, call.Signature, call.ParameterTypes, local)
                || (call.Receiver is MemberAccessExpression access && !TypeNameEmitter.IsReferenceKind(access.Receiver.Type)
                    && RefStorage(access.Receiver, local)),
            IndexExpression index => !TypeNameEmitter.IsReferenceKind(index.Receiver.Type) && RefStorage(index.Receiver, local),
            LocalFunctionStatement or LambdaExpression or AsyncBlockExpression or AsyncExpression { IsLift: true } => Reads(step.Node, local),
            _ => false,
        };
    }
}