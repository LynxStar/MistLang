using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private static HashSet<LocalVariable> Captures(IEnumerable<object> roots)
    {
        var captured = new HashSet<LocalVariable>();
        var aliases = new List<(LocalVariable Name, Expression Source)>();
        foreach(var root in roots)
        {
            foreach(var (node, nested) in BodyWalker.DescendantsAndSelf(root, false,
                (item, inside) => inside || item is LambdaExpression or LocalFunctionStatement))
            {
                switch(node)
                {
                    case LocalReferenceExpression reference when nested:
                        _ = captured.Add(reference.Local);
                        break;
                    case LocalDeclarationStatement { Local: var local, Initializer: { } source }
                        when StructLeases.Of(local, LifetimeLowering.Active.Tiers, true, false) == StructLease.Location:
                        aliases.Add((local, source));
                        break;
                    case IsPatternExpression test:
                        aliases.AddRange(WholeBindings(test.Pattern).Select(name => (name, test.Scrutinee)));
                        break;
                    case SwitchExpression choice:
                        aliases.AddRange(choice.Arms.SelectMany(arm => WholeBindings(arm.Pattern)).Select(name => (name, choice.Scrutinee)));
                        break;
                }
            }
        }

        foreach(var (name, source) in Enumerable.Reverse(aliases))
        {
            if(captured.Contains(name) && RepeatableLocation(source))
            {
                captured.UnionWith(BodyWalker.DescendantsAndSelf(source).OfType<LocalReferenceExpression>().Select(reference => reference.Local));
            }
        }

        return captured;
    }

    // C# closures cannot hold a scoped ref. During an exclusive loan the captured local can stand
    // for it, provided every exit restores the caller's storage, including a return or throw.
    private static void CaptureLentParameters(Method method, Block body, Func<Parameter, string>? spell, CSharpWriter writer, List<(string?, string)> held)
    {
        if(!method.ParametersList.Any(LendingConvention.ByLocation) || AsyncPromotion.EmitsAsync(method))
        {
            return;
        }

        foreach(var local in Captures([body]))
        {
            if(local.Parameter is not { } parameter || !method.ParametersList.Contains(parameter) || !LendingConvention.ByLocation(parameter))
            {
                continue;
            }

            var original = spell?.Invoke(parameter) ?? IdentifierSpelling.Of(parameter.Name);
            var captured = TemporaryName();
            if(ParameterEmitter.TakesAccessor(method, parameter))
            {
                var incoming = ParameterEmitter.Accessor(parameter);
                var cell = AsyncLentLocations.CellType(TypeNameEmitter.Emit(parameter.Type));
                writer.WriteLine($"var {captured} = {incoming} ?? MistOwnership.Capture(new {cell}({original}));");
                LocalNames.BindLocationAlias(local, $"{captured}()");
                held.Add((null, $"if ({incoming} is null) {{ {original} = {captured}(); }}"));
            }
            else
            {
                writer.WriteLine($"var {captured} = {original};");
                LocalNames.BindLocationAlias(local, captured);
                held.Add((null, $"{original} = {captured};"));
            }
        }
    }

    private static void EmitFor(ForStatement loop, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(loop.Initializer is LocalDeclarationStatement declaration)
        {
            var awaitFollows = AwaitFollows(loop, declaration);
            var lease = StructLeases.Of(declaration.Local, LifetimeLowering.Active.Tiers, addressable: true, asynchronous: false);
            var release = DropInsertion.ReleaseOf(declaration, LifetimeLowering.Active, awaitFollows);
            if(lease != StructLease.AsDeclared || release != LifetimeRelease.None || (declaration.Local.IsRef && awaitFollows))
            {
                using(writer.Block())
                {
                    if(release == LifetimeRelease.None)
                    {
                        EmitLocalDeclaration(declaration, writer, diagnostics, awaitFollows, [loop]);
                        EmitLoop(loop, initialized: true, writer, diagnostics);
                    }
                    else
                    {
                        var guard = LifetimeLowering.Declare(declaration, release, writer, diagnostics, awaitFollows);
                        EmitWrapped([(guard, ReleaseLocal(declaration.Local))],
                            0, () => EmitLoop(loop, initialized: true, writer, diagnostics), writer);
                    }
                }

                return;
            }
        }

        EmitLoop(loop, initialized: false, writer, diagnostics);
    }

    private static bool AwaitFollows(ForStatement loop, LocalDeclarationStatement declaration)
    {
        return AwaitPrecedesRead(declaration, new object?[] { loop.Condition, loop.Iterator, loop.Body }.OfType<object>(), repeated: true);
    }

    private static void EmitLocalDeclaration(
        LocalDeclarationStatement declaration, CSharpWriter writer, DiagnosticBag diagnostics, bool awaitFollows,
        IEnumerable<Statement>? following = null)
    {
        var local = declaration.Local;
        var tiers = LifetimeLowering.Active.Tiers;
        var lease = StructLeases.Of(local, tiers, addressable: true, asynchronous: false);
        if(lease == StructLease.AsDeclared && local.IsRef && awaitFollows)
        {
            EmitResumedRef(declaration, following, diagnostics);
            return;
        }

        var locationPlan = default(LentLocation);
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

        if(lease == StructLease.Location && following is not null && declaration.Initializer is { } lenderExpression
            && Captures(following).Contains(local))
        {
            if(RepeatableLocation(lenderExpression))
            {
                LocalNames.BindLocationAlias(local, RenderDirectLocation(lenderExpression, diagnostics));
                return;
            }

            if(ArrayStorage(lenderExpression, diagnostics) is { } element)
            {
                writer.WriteLine($"_ = {element.Selection};");
                writer.WriteLine($"_ = {element.Location};");
                LocalNames.BindLocationAlias(local, element.Location);
                return;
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

            if(CanResumeByCopy(local, tiers))
            {
                lease = StructLease.Clone;
            }
            else if((local.DeclarationNode ?? declaration.Initializer?.Node) is { } at)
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

        var name = LocalNames.Of(local);
        var type = TypeNameEmitter.EmitInferable(local.Type);
        var declared = $"{keyword}{type} {name}";
        if(declaration.Initializer is not { } initializer)
        {
            writer.WriteLine($"{declared};");
        }
        else if(LifetimeLowering.Active.Bound(declaration) is { Count: > 0 } owners)
        {
            var reference = keyword.Length > 0;
            writer.WriteLine(reference ? $"scoped {declared} = ref System.Runtime.CompilerServices.Unsafe.NullRef<{type}>();" : $"{declared};");
            EmitWithPatternOwners(owners, () => emitInitializer(initializer, name), writer);
        }
        else
        {
            emitInitializer(initializer, declared);
        }

        if(local.IsDiscard)
        {
            writer.WriteLine($"_ = {name};");
        }

        void emitInitializer(Expression value, string lead)
        {
            using var hoisted = EmitHoisted(UnitHoisting.Plan(value, location: location, readOnly: readOnly), writer, diagnostics);
            writer.Write(lead);
            writer.Append(keyword.Length == 0 ? " = " : " = ref ");
            var clones = CloneDemand.Clones ?? FlowGraphs.Shared.Clones;
            if(location)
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
                EmitCoerced(value, local.Type, writer, diagnostics);
            }

            writer.Append(";");
            writer.AppendLine();
        }
    }

    private static void EndReadonlyArguments(Expression? initializer, CSharpWriter writer)
    {
        if(initializer is null)
        {
            return;
        }

        foreach(var value in LentValues.ReadonlyArgumentTemporaries(initializer).Reverse())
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
        return CanResumeByCopy(declaration.Local, tiers)
            && (StructLeases.ResumableLender(declaration.Initializer, tiers) is null || following is null || ReplayRefusal(following, declaration.Local) is not null);
    }

    private static bool CanResumeByCopy(LocalVariable local, LocalTiers tiers)
    {
        return tiers.Of(local) == Holder.Borrowed && LendingConvention.Located(local.Type) && LendingConvention.AllowsCopy(local.Type);
    }

    private static string? ReplayRefusal(IEnumerable<Statement> following, LocalVariable local)
    {
        foreach(var node in following.SelectMany(BodyWalker.DescendantsAndSelf))
        {
            var reason = node switch
            {
                LambdaExpression or LocalFunctionStatement or AsyncBlockExpression or AsyncExpression { IsLift: true }
                    => "it is used inside a nested callable or async lift",
                ForStatement or ForEachStatement or WhileStatement when ContainsAwait(node)
                    => "it is used in a loop that awaits",
                Expression when ContainsAwait(node) => "it is used in the same expression as an await",
                _ => null,
            };
            if(reason is not null && Reads(node, local))
            {
                return reason;
            }
        }

        return null;
    }

    private static bool AwaitPrecedesRead(LocalDeclarationStatement declaration, IEnumerable<object> following, bool repeated = false)
    {
        var lease = StructLeases.Of(declaration.Local, LifetimeLowering.Active.Tiers, addressable: true, asynchronous: false);
        var ordinaryRef = lease == StructLease.AsDeclared && declaration.Local.IsRef;
        if(blockingAwaits || (!ordinaryRef && lease is not (StructLease.Location or StructLease.ReadonlyLocation)))
        {
            return false;
        }

        var nodes = following.ToList();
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
            return RefReadsResumed(nodes.Cast<Statement>().ToList(), declaration.Local);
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
                && LifetimeLowering.ReleaseOf(declaration, [.. statements.Skip(index + 1).OfType<Statement>()]) is not LifetimeRelease.None
                => (true, declaration.Initializer),
            TupleDeconstructionStatement tuple when tuple.Targets.Any(target => TaskResult.Awaits(target.Type)
                && LifetimeLowering.Active.ReleaseOf(target) is not LifetimeRelease.None) => (true, tuple.Initializer),
            _ => (false, null),
        };
        return awaits;
    }

    private static bool Reads(object node, LocalVariable local)
    {
        return BodyWalker.DescendantsAndSelf(node)
            .Any(found => found is LocalReferenceExpression reference && ReferenceEquals(reference.Local, local));
    }

    internal static bool ContainsAwait(object node)
    {
        return node switch
        {
            LambdaExpression or LocalFunctionStatement or AsyncBlockExpression or AsyncExpression { IsLift: true } => false,
            Expression expression when CompletesPromoted(expression) || TaskResult.Dropped(expression) is not null => true,
            ExpressionStatement statement when DropInsertion.CompletesConditionalTaskImmediately(statement.Expression)
                || DropInsertion.IsDiscardedTask(statement.Expression) => true,
            Block block => Enumerable.Range(0, block.Statements.Count)
                .Any(index => AwaitsAtExit(block.Statements, index, out _) || ContainsAwait(block.Statements[index])),
            _ => BodyWalker.ChildrenOf(node).Any(ContainsAwait),
        };
    }
}