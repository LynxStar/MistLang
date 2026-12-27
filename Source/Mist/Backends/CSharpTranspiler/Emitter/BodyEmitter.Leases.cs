using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    internal static bool CanScopeRefInitializer => awaitsCleanup && !blockingAwaits;

    private static void EmitFor(ForStatement loop, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(loop.Initializer is LocalDeclarationStatement declaration)
        {
            var tiers = LifetimeLowering.Active.Tiers;
            var awaitFollows = AwaitFollows(loop, declaration, tiers);
            var lease = StructLeases.Of(declaration.Local, tiers, addressable: true, asynchronous: false);
            var release = DropInsertion.ReleaseOf(declaration, LifetimeLowering.Active, awaitFollows);
            var receivers = declaration.Initializer is { } initializer ? LentValues.InitializerReceivers(EmissionFlow.Graphs, initializer).ToList() : [];
            if(lease != StructLease.AsDeclared || release != LifetimeRelease.None || (declaration.Local.IsRef && awaitFollows)
                || LocalNames.RefReplays(declaration, after: false).Any() || LocalNames.RefReplays(declaration, after: true).Any()
                || LocalNames.HasCell(declaration.Local) || HasSuspendedStorage(declaration.Local)
                || LocalReceiverLambdas.Of(declaration.Local) is not null
                || CapturedReceivers.Box(declaration.Local) is not null || CapturedReceivers.TracksAlias(declaration.Local) || receivers.Count > 0
                || LifetimeLowering.ScopedInitializerReceivers(declaration).Count > 0)
            {
                using(writer.Block())
                {
                    if(release == LifetimeRelease.None)
                    {
                        EmitStoredLocal(declaration, writer, diagnostics, awaitFollows, [loop]);
                        EndLentValues(receivers, writer);
                        EmitLoop(loop, initialized: true, writer, diagnostics);
                    }
                    else
                    {
                        EmitRefReplays(declaration, writer);
                        var guard = LifetimeLowering.Declare(declaration, release, writer, diagnostics, awaitFollows);
                        EmitWrapped([(guard, ReleaseLocal(declaration.Local))], 0, () =>
                        {
                            EndLentValues(receivers, writer);
                            EmitRefReplays(declaration, writer, after: true);
                            EmitLoop(loop, initialized: true, writer, diagnostics);
                        }, writer);
                    }
                }

                return;
            }
        }

        if(loop.Initializer is ExpressionStatement start && LifetimeLowering.Lends(start))
        {
            using(writer.Block())
            {
                EmitStatements([start], 0, writer, diagnostics);
                EmitLoop(loop, initialized: true, writer, diagnostics);
            }

            return;
        }

        EmitLoop(loop, initialized: false, writer, diagnostics);
    }

    internal static bool AwaitFollows(ForStatement loop, LocalDeclarationStatement declaration, LocalTiers tiers)
    {
        if(declaration.Local.IsRef && HasRebind([loop], declaration.Local))
        {
            return !blockingAwaits && RefReadsResumed([loop], declaration.Local) is not null;
        }

        return AwaitPrecedesRead(declaration, new object?[] { loop.Condition, loop.Iterator, loop.Body }.OfType<object>(), tiers, repeated: true);
    }

    private static void EmitLocalDeclaration(
        LocalDeclarationStatement declaration, CSharpWriter writer, DiagnosticBag diagnostics, bool awaitFollows,
        IEnumerable<Statement>? following = null)
    {
        var receivers = LifetimeLowering.ScopedInitializerReceivers(declaration);
        using var evaluating = receivers.Count == 0 ? PrepareLocalInitializer(declaration, writer, diagnostics) : null;
        var local = declaration.Local;
        var construction = ConstructionLowering.Declare(local, writer);
        var tracksOwner = !local.IsRef && ConstructionLowering.TracksStackOwner(TypeNameEmitter.Closed(local.Type));
        var stackConstruction = tracksOwner && declaration.Initializer is not null ? TemporaryName() : null;
        using var ownerValue = stackConstruction is null ? null : EnterOwnerValue(declaration.Initializer!, stackConstruction);
        if(stackConstruction is not null)
        {
            writer.WriteLine($"var {stackConstruction} = {ConstructionLowering.Runtime()}.Call.Create();");
        }
        else
        {
            ConstructionLowering.DeclareOwner(local, writer);
        }

        var tiers = LifetimeLowering.Active.Tiers;
        var lease = StructLeases.Of(local, tiers, addressable: true, asynchronous: false);
        if(local.IsRef && awaitFollows && (lease == StructLease.AsDeclared || (following is not null && HasRebind(following, local))))
        {
            if(EmitResumedRef(declaration, following?.ToList(), diagnostics))
            {
                return;
            }

            awaitFollows = false;
        }

        if((lease is StructLease.Location or StructLease.ReadonlyLocation || (local.IsRef && local.IsReadonly))
            && declaration.Initializer is { } borrowed && SameLocationType(local.Type, borrowed.Type)
            && ForwardedBorrow(borrowed) is { } loan)
        {
            borrowerAliases![local] = loan;
            return;
        }

        if(!awaitFollows && (lease == StructLease.ReadonlyLocation || (local.IsRef && local.IsReadonly))
            && declaration.Initializer is { } sourceLoan && SameLocationType(local.Type, sourceLoan.Type)
            && ReturnedLoanCall(sourceLoan) is { } call)
        {
            EmitLoanAlias(local, call, writer, diagnostics);
            return;
        }

        if(lease == StructLease.Location && declaration.Initializer is { } carrierSource
            && EmitLocatedLease(local, carrierSource, awaitFollows, writer, diagnostics))
        {
            return;
        }

        var locationPlan = default(LentLocation);
        if(awaitFollows && lease is StructLease.Location or StructLease.ReadonlyLocation && declaration.Initializer is { } stored
            && SameLocationType(local.Type, stored.Type) && StoredPayloadRoot(LocationOperand(stored)) is not null)
        {
            using var hoisted = EmitHoisted(UnitHoisting.Plan(stored, location: true), writer, diagnostics);
            var payload = RenderBoundLocation(stored, readOnly: false, diagnostics);
            LocalNames.BindLocationAlias(local, payload);
            LocalNames.BindReplayedLocation(local, payload);
            return;
        }

        if(lease is StructLease.Location or StructLease.ReadonlyLocation)
        {
            if(declaration.Initializer is { } source)
            {
                locationPlan = PlanLocation(source, local.Type);
                if(!locationPlan.MayHoldSource && IsHeld(source) && SameLocationType(source.Type, local.Type))
                {
                    locationPlan = locationPlan with { MayHoldSource = true };
                }
            }

            if(!locationPlan.MayHoldSource || awaitFollows)
            {
                lease = StructLeases.Of(local, tiers, locationPlan.MayHoldSource, awaitFollows);
            }
        }

        if(lease == StructLease.AsyncLocation)
        {
            var lender = StructLeases.ResumableLender(declaration.Initializer, tiers);
            var refusal = following is null ? "it is used in a loop that awaits" : ReplayRefusal(following, local);
            if(lender is not null && refusal is null)
            {
                LocalNames.BindLocationAlias(local, lender);
                return;
            }

            if(refusal is null && declaration.Initializer is { } selectedSource
                && ResumeSelection(LocationOperand(selectedSource), writer, diagnostics) is { } selection)
            {
                LocalNames.BindLocationAlias(local, selection);
                return;
            }

            if(StructLeases.WithoutResumableLocation(local, tiers, lease) == StructLease.Clone && declaration.Initializer is { } initializerSource
                && HasLenderSelection(initializerSource))
            {
                LocalNames.RefusedAlias(local);
                diagnostics.ReportAtNodeTyped(BackendDiagnostics.LentLocationInAsync, local.DeclarationNode ?? initializerSource.Node, null,
                    new NameValue(local.Name),
                    new EnumValue("the selected lender cannot be reacquired after suspension. Keep the lease and its uses on the same side of the await"));
                return;
            }

            lease = StructLeases.WithoutResumableLocation(local, tiers, lease);
            if(lease == StructLease.AsyncLocation && (local.DeclarationNode ?? declaration.Initializer?.Node) is { } at)
            {
                var reason = lender is null
                    ? "its lender must be a directly named, unnarrowed, non-stack-only value local with its own storage, not a lease, ref alias, parameter or other indirect location"
                    : refusal!;
                LocalNames.RefusedAlias(local);
                diagnostics.ReportAtNodeTyped(BackendDiagnostics.LentLocationInAsync, at, null,
                    new NameValue(local.Name), new EnumValue(reason));
            }
        }

        var location = lease is StructLease.Location or StructLease.ReadonlyLocation;
        var readOnly = lease == StructLease.ReadonlyLocation;
        var keyword = lease switch
        {
            StructLease.Location => "ref ",
            StructLease.ReadonlyLocation => "ref readonly ",
            StructLease.AsDeclared => RefKeywords.For(local.IsRef, local.IsReadonly),
            _ => "",
        };

        var readonlyReference = keyword == "ref readonly ";
        var name = LocalNames.Identifier(local);
        var storage = SuspendedStorageType(local);
        var inferred = keyword.Length == 0 && receivers.Count == 0 && DynamicOperands.IsNamedClosing(declaration.Initializer) && !DynamicOperands.Spells(local.Type);
        if(inferred && storage is null)
        {
            LocalNames.TakeInitializerType(local);
        }

        var type = storage ?? (inferred ? "var" : TypeNameEmitter.EmitInferable(local.Type));
        var scoped = LifetimeLowering.Active.RefScopes.RequiresScoped(local) ? "scoped " : "";
        var declared = $"{scoped}{keyword}{type} {name}";
        string? returnedState = null;

        if(declaration.Initializer is not { } initializer)
        {
            if(storage is not null)
            {
                writer.WriteLine($"{declared} = new {storage}(null);");
            }
            else if(CapturedReceivers.Box(local) is not null)
            {
                CapturedReceivers.EmitBinding(local, "default!", writer);
            }
            else
            {
                var absent = LifetimeLowering.Active.TaskOf(local) is not null
                    && (LifetimeLowering.Active.ReleaseOf(local) is not LifetimeRelease.None || replacedTasks?.ContainsKey(local) == true);
                writer.WriteLine(absent ? $"{declared} = default!;" : construction is null ? $"{declared};" : $"{declared} = default;");
            }
        }
        else if(receivers.Count > 0 || LifetimeLowering.Active.Bound(declaration).Count > 0)
        {
            string? preparedState = null;
            if(keyword.Length > 0)
            {
                preparedState = TemporaryName();
                writer.WriteLine($"var {preparedState} = {ConstructionLowering.Runtime()}.Call.Create();");
                writer.WriteLine($"scoped {keyword}{type} {name} = ref {TypeNames.Of("System.Runtime.CompilerServices.Unsafe")}.NullRef<{type}>();");
            }
            else if(type == "var" && receivers.Count > 0)
            {
                writer.WriteLine($"{declared} = {AnonymousReach.DefaultWitness(local.Type)};");
            }
            else
            {
                writer.WriteLine($"{declared};");
            }

            EmitWithInitializerReceivers(declaration.Captures, initializer, receivers, () =>
            {
                using var captures = receivers.Count > 0 ? AtStatement(initializer, writer, diagnostics) : null;
                EmitWithPatternOwners(LifetimeLowering.Active.Bound(declaration), () => emitInitializer(initializer, name, preparedState), writer);
            }, writer, diagnostics, location, readOnly);
        }
        else
        {
            emitInitializer(initializer, declared);
        }

        if(declaration.Initializer is not null)
        {
            if(stackConstruction is not null && keyword.Length == 0)
            {
                var state = ConstructionLowering.BindLocalState(local);
                writer.WriteLine($"var {state} = {stackConstruction}.ReturnConstructed;");
            }

            CapturedReceivers.EmitBinding(local, name, writer);
            if(returnedState is not null)
            {
                ConstructionLowering.Alias(local, $"{returnedState}.ResultReference", writer);
            }
            else if((local.IsRef || (tracksOwner && keyword.Length > 0)) && declaration.Initializer is { } aliased
                && (ConstructionLowering.Carries(TypeNameEmitter.Closed(local.Type)) || tracksOwner || ConstructionLowering.TracksProjectedLocal(local)))
            {
                var flag = ConstructionFlag(LocationOperand(aliased), RenderLocation(aliased, diagnostics))
                    ?? $"{ConstructionLowering.Runtime()}.Call.Create().ResultReference";
                ConstructionLowering.Alias(local, flag, writer);
            }
        }

        if(local.IsDiscard)
        {
            writer.WriteLine($"_ = {name};");
        }

        void emitInitializer(Expression value, string lead, string? preparedState = null)
        {
            using var hoisted = EmitHoisted(UnitHoisting.Plan(value, location: keyword.Length > 0, readOnly: readonlyReference), writer, diagnostics);
            var returnedLocation = keyword.Length > 0 ? ConstructionReferenceCall(value) : null;
            var pairedLocation = returnedLocation is null && keyword.Length > 0
                ? AliasTransfer(value, readonlyReference, diagnostics) : null;
            if(returnedLocation is not null || pairedLocation is not null)
            {
                returnedState = preparedState ?? TemporaryName();
                if(preparedState is null)
                {
                    writer.WriteLine($"var {returnedState} = {ConstructionLowering.Runtime()}.Call.Create();");
                }
            }

            writer.Write(lead);
            writer.Append(keyword.Length == 0 ? " = " : " = ref ");
            if(storage is not null)
            {
                writer.Append($"new {storage}(");
            }

            var clones = CloneDemand.Clones ?? EmissionFlow.Graphs.Clones;
            var track = CapturedReceivers.TracksAlias(local) || CapturedReceivers.CarriesReceiverStorage(local.Type);
            if(keyword.Length == 0 || !track || !EmitTrackedReceiverLocation(value, writer, diagnostics, readonlyReference))
            {
                if(returnedLocation is not null && returnedState is not null)
                {
                    EmitConstructionReferenceCall(returnedLocation, returnedState, writer, diagnostics);
                }
                else if(pairedLocation is not null)
                {
                    writer.Append(pairedLocation(returnedState!));
                }
                else if(location)
                {
                    EmitLocation(value, locationPlan, writer, diagnostics, readOnly);
                }
                else if(LentCopies.Lease(lease, declaration, clones) is { } copy)
                {
                    var counter = 0;
                    writer.Append(StructCopyEmitter.Copy(RenderAt(value, PostfixPrecedence, diagnostics), copy, clones, ref counter));
                }
                else
                {
                    using var throughBase = keyword.Length == 0 ? null : LocatingThroughBase(value);
                    if(construction is not null)
                    {
                        EmitConstructedStore(value, local.Type, construction, writer, diagnostics);
                    }
                    else
                    {
                        EmitCoerced(value, local.Type, writer, diagnostics);
                    }
                }
            }

            writer.Append(storage is null ? ";" : ");");
            writer.AppendLine();
        }
    }

    private static IDisposable? PrepareLocalInitializer(LocalDeclarationStatement declaration, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        EvaluateAhead(declaration.Captures, writer, diagnostics);
        return AtStatement(declaration.Initializer, writer, diagnostics);
    }

    private static void EmitWithInitializerReceivers(IReadOnlyList<SlotCapture> captures, Expression value, IReadOnlyList<Expression> receivers,
        Action initialize, CSharpWriter writer, DiagnosticBag diagnostics, bool location = false, bool readOnly = false)
    {
        if(receivers.Count == 0)
        {
            initialize();
            return;
        }

        if(!blockingAwaits && receivers.Any(receiver => RefStructs.Is(receiver.Type))
            && ContainsAwait(value))
        {
            EvaluateAhead(captures, writer, diagnostics);
            new InitializerPaths(receivers, writer, diagnostics).Emit(value, location, readOnly, initialize);
            return;
        }

        EmitInitializerCleanup(receivers, () =>
        {
            EvaluateAhead(captures, writer, diagnostics);
            initialize();
        }, writer);
    }

    private static void EmitInitializerCleanup(IReadOnlyList<Expression> receivers, Action initialize, CSharpWriter writer)
    {
        using(writer.Block())
        {
            List<(string?, string)> held = [.. receivers.Select(value => LifetimeLowering.Hold(value, writer))
                .Select(value => ((string?)value.Flag, ReleasedAtScope(value.Temp, value.Type)))];
            EmitWrapped(held, 0, initialize, writer);
        }

        LifetimeLowering.ForgetInitializerReceivers(receivers);
    }

    private static void EndInitializerLoans(Expression? initializer, CSharpWriter writer)
    {
        if(initializer is not null)
        {
            EndLentValues(LentValues.InitializerReceivers(EmissionFlow.Graphs, initializer).Concat(LentValues.ReadonlyArgumentTemporaries(EmissionFlow.Graphs, initializer)), writer);
        }
    }

    private static void EndReadonlyArguments(Expression? initializer, CSharpWriter writer)
    {
        if(initializer is not null)
        {
            EndLentValues(LentValues.ReadonlyArgumentTemporaries(EmissionFlow.Graphs, initializer).Concat(LentValues.Receivers(EmissionFlow.Graphs, initializer)), writer);
        }
    }

    private static void EndLentValues(IEnumerable<Expression> values, CSharpWriter writer)
    {
        foreach(var value in values.Reverse())
        {
            if(LifetimeLowering.LentAt(value) is var (temp, flag))
            {
                writer.WriteLine($"if ({flag})");
                using(writer.Block())
                {
                    writer.WriteLine($"{flag} = false;");
                    EmitRelease(temp, value.Type, writer);
                }
            }
        }
    }

    internal static bool ResumesByCopy(LocalDeclarationStatement declaration, LocalTiers tiers, IEnumerable<Statement>? following)
    {
        return !LocalNames.ReplaysLoan(declaration.Local)
            && StructLeases.WithoutResumableLocation(declaration.Local, tiers, StructLease.AsyncLocation) == StructLease.Clone
            && (StructLeases.ResumableLender(declaration.Initializer, tiers) is null || following is null || ReplayRefusal(following, declaration.Local) is not null);
    }

    private static string? ReplayRefusal(IEnumerable<Statement> following, LocalVariable local, bool includePatternExits = true)
    {
        foreach(var node in following.SelectMany(BodyWalker.DescendantsAndSelf))
        {
            var reason = node switch
            {
                LambdaExpression or LocalFunctionStatement or AsyncBlockExpression or AsyncExpression { IsLift: true }
                    => "it is used inside a nested callable or async lift",
                ForStatement or ForEachStatement or WhileStatement when ContainsAwait(node, null, includePatternExits)
                    => "it is used in a loop that awaits",
                Expression when ContainsAwait(node, null, includePatternExits) => "it is used in the same expression as an await",
                _ => null,
            };
            if(reason is not null && Reads(node, local))
            {
                return reason;
            }
        }

        return null;
    }

    internal static bool AwaitPrecedesRead(LocalDeclarationStatement declaration, IEnumerable<object> following, LocalTiers tiers, bool repeated = false)
    {
        var lease = StructLeases.Of(declaration.Local, tiers, addressable: true, asynchronous: false);
        var nodes = following.ToList();
        var ordinaryRef = declaration.Local.IsRef && (lease == StructLease.AsDeclared || HasRebind(nodes, declaration.Local));
        if(blockingAwaits || (!ordinaryRef && lease is not (StructLease.Location or StructLease.ReadonlyLocation)))
        {
            return false;
        }

        if(nodes.Exists(node => BodyWalker.DescendantsAndSelf(node)
            .Any(found => found is AsyncBlockExpression or AsyncExpression { IsLift: true } && Reads(found, declaration.Local))))
        {
            return true;
        }

        if(repeated)
        {
            return nodes.Exists(ContainsAwait) && nodes.Exists(node => Reads(node, declaration.Local));
        }

        if(ordinaryRef)
        {
            return RefReadsResumed(nodes.Cast<Statement>().ToList(), declaration.Local) is not null;
        }

        var awaited = false;
        return ReadsResumed(nodes, declaration.Local, ref awaited);
    }

    private static bool ReadsResumed(IReadOnlyList<object> statements, LocalVariable local, ref bool awaited)
    {
        var awaitsAtExit = false;
        for(var i = 0; i < statements.Count; i++)
        {
            if(AwaitsAtExit(statements, i, out var evaluated))
            {
                awaitsAtExit = true;
                if(evaluated is not null && ReadsResumed(evaluated, local, ref awaited))
                {
                    return true;
                }
            }
            else if(ReadsResumed(statements[i], local, ref awaited))
            {
                return true;
            }
        }

        awaited |= awaitsAtExit;
        return false;
    }

    private static bool ReadsResumed(object node, LocalVariable local, ref bool awaited)
    {
        switch(node)
        {
            case Block block:
                return ReadsResumed(block.Statements, local, ref awaited);
            case IfStatement branch when !awaited:
                if(ReadsResumed(branch.Condition, local, ref awaited))
                {
                    return true;
                }

                var then = awaited;
                var otherwise = awaited;
                if(ReadsResumed(branch.ThenBranch, local, ref then)
                    || (branch.ElseBranch is { } alternative && ReadsResumed(alternative, local, ref otherwise)))
                {
                    return true;
                }

                awaited = then || otherwise;
                return false;
            default:
                awaited |= ContainsAwait(node);
                return awaited && Reads(node, local);
        }
    }

    private static bool AwaitsAtExit(IReadOnlyList<object> statements, int index, out Expression? evaluated)
    {
        (var awaits, evaluated) = statements[index] switch
        {
            ExpressionStatement statement when DropInsertion.IsDiscardedTask(statement.Expression) => (true, statement.Expression),
            LocalDeclarationStatement declaration when TaskResult.Awaits(declaration.Local.Type)
                && statements.Skip(index + 1).OfType<Statement>().ToList() is var later
                && LifetimeLowering.ReleaseOf(declaration, later) is var release
                && (release is not LifetimeRelease.None || (awaitsCleanup && (ReplacedTasks.Owed(EmissionFlow.Graphs, declaration, later, release).Count > 0 || ReplacedTasks.OwesLast(declaration.Local, declaration.Local.Type, later, release))))
                => (true, declaration.Initializer),
            TupleDeconstructionStatement tuple when tuple.Targets.Any(target => TaskResult.Awaits(target.Type)
                && (LifetimeLowering.Active.ReleaseOf(target) is not LifetimeRelease.None
                    || (awaitsCleanup && statements.Skip(index + 1).OfType<Statement>().ToList() is var rest
                        && (ReplacedTasks.Owed(EmissionFlow.Graphs, target, [tuple, .. rest], LifetimeRelease.None, HeldTask.Unread).Count > 0
                            || ReplacedTasks.OwesLast(target, target.Type, rest, LifetimeRelease.None)))))
                => (true, tuple.Initializer),
            _ => (false, null),
        };
        if(!awaits && awaitsCleanup && statements[index] is Statement starting)
        {
            awaits = FreshReceivers.In(EmissionFlow.Graphs, starting).Any(started => TaskResult.Awaits(started.Type));
        }

        return awaits;
    }

    private static bool Reads(object node, LocalVariable local)
    {
        return BodyWalker.DescendantsAndSelf(node)
            .Any(found => found is LocalReferenceExpression reference && ReferenceEquals(reference.Local, local));
    }

    internal static bool ContainsAwait(object node)
    {
        return ContainsAwait(node, null);
    }

    // C# cannot keep a stack-only temporary across a suspension, and a hold may run to the end of the enclosing block.
    internal static bool MaySuspendHolding(object held, bool awaitFollows = false)
    {
        return !blockingAwaits && (awaitFollows || ContainsAwait(held) || (awaitsCleanup && held is Statement statement && !EndsWithItsExpression(statement)));
    }

    private static bool EndsWithItsExpression(Statement statement)
    {
        return statement is ReturnStatement || (statement is ExpressionStatement evaluated && !DropInsertion.IsDiscardedTask(evaluated.Expression));
    }

    internal static bool ContainsAwait(object node, IReadOnlySet<Expression>? evaluated, bool includePatternExits = true)
    {
        return node switch
        {
            LambdaExpression or LocalFunctionStatement or AsyncBlockExpression or AsyncExpression { IsLift: true } => false,
            Expression expression when evaluated?.Contains(expression) == true => false,
            SwitchArm or IsPatternExpression when includePatternExits && (LifetimeLowering.Active.AwaitsPatternExit(node) || AwaitsPatternDrop(node)) => true,
            Expression expression when CompletesPromoted(expression) || TaskResult.Dropped(expression) is not null || AwaitsEndingValue(expression) => true,
            ExpressionStatement statement when DropInsertion.CompletesConditionalTaskImmediately(statement.Expression)
                || DropInsertion.IsDiscardedTask(statement.Expression) => true,
            Block block => Enumerable.Range(0, block.Statements.Count)
                .Any(index => AwaitsAtExit(block.Statements, index, out _) || ContainsAwait(block.Statements[index], evaluated, includePatternExits)),
            _ => BodyWalker.ChildrenOf(node).Any(child => ContainsAwait(child, evaluated, includePatternExits)),
        };
    }
}