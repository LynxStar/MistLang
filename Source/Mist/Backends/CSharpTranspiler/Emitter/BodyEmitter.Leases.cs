using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private static void EmitFor(ForStatement loop, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(loop.Initializer is LocalDeclarationStatement declaration)
        {
            var awaitFollows = AwaitFollows(loop, declaration);
            var lease = StructLeases.Of(declaration.Local, LifetimeLowering.Active.Tiers, addressable: true, asynchronous: false);
            var release = DropInsertion.ReleaseOf(declaration, LifetimeLowering.Active, awaitFollows);
            if(lease != StructLease.AsDeclared || release != LifetimeRelease.None || HasSuspendedStorage(declaration.Local)
                || CapturedReceivers.Box(declaration.Local) is not null || CapturedReceivers.TracksAlias(declaration.Local))
            {
                using(writer.Block())
                {
                    if(release == LifetimeRelease.None)
                    {
                        EmitStatement(declaration, writer, diagnostics, awaitFollows);
                        EmitLoop(loop, initialized: true, writer, diagnostics);
                    }
                    else
                    {
                        var guard = LifetimeLowering.Declare(declaration, release, writer, diagnostics, awaitFollows);
                        EmitWrapped([(guard, Released(LocalSlot(declaration.Local), declaration.Local.Type))],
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
        LocalDeclarationStatement declaration, CSharpWriter writer, DiagnosticBag diagnostics, bool awaitFollows)
    {
        EvaluateAhead(declaration.Captures, writer, diagnostics);
        using var evaluating = AtStatement(declaration.Initializer, writer, diagnostics);
        var local = declaration.Local;
        var tiers = LifetimeLowering.Active.Tiers;
        var lease = StructLeases.Of(local, tiers, addressable: true, asynchronous: false);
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

        if(lease == StructLease.AsyncLocation && (local.DeclarationNode ?? declaration.Initializer?.Node) is { } at)
        {
            diagnostics.ReportAtNodeTyped(BackendDiagnostics.LentLocationInAsync, at, null,
                new NameValue(local.Name), new EnumValue("it is read after an await in its scope"));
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

        var name = LocalNames.Binding(local);
        var storage = SuspendedStorageType(local);
        var type = storage ?? TypeNameEmitter.EmitInferable(local.Type);
        var declared = $"{keyword}{type} {name}";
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
                writer.WriteLine($"{declared};");
            }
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

        if(declaration.Initializer is not null)
        {
            CapturedReceivers.EmitBinding(local, name, writer);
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
            if(storage is not null)
            {
                writer.Append($"new {storage}(");
            }

            var clones = CloneDemand.Clones ?? FlowGraphs.Shared.Clones;
            var track = CapturedReceivers.TracksAlias(local) || CapturedReceivers.CarriesReceiverStorage(local.Type);
            if(keyword.Length == 0 || !track || !EmitTrackedReceiverLocation(value, writer, diagnostics, keyword == "ref readonly "))
            {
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
                    using var throughBase = keyword.Length == 0 ? null : LocatingThroughBase(value);
                    EmitCoerced(value, local.Type, writer, diagnostics);
                }
            }

            writer.Append(storage is null ? ";" : ");");
            writer.AppendLine();
        }
    }

    private static bool AwaitPrecedesRead(LocalDeclarationStatement declaration, IEnumerable<object> following, bool repeated = false)
    {
        if(blockingAwaits || StructLeases.Of(declaration.Local, LifetimeLowering.Active.Tiers, addressable: true, asynchronous: false)
            is not (StructLease.Location or StructLease.ReadonlyLocation))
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

    private static bool ContainsAwait(object node)
    {
        return node switch
        {
            LambdaExpression or LocalFunctionStatement or AsyncBlockExpression or AsyncExpression { IsLift: true } => false,
            Expression expression when CompletesPromoted(expression) || TaskResult.Dropped(expression) is not null => true,
            ExpressionStatement statement when DropInsertion.IsDiscardedTask(statement.Expression) => true,
            Block block => Enumerable.Range(0, block.Statements.Count)
                .Any(index => AwaitsAtExit(block.Statements, index, out _) || ContainsAwait(block.Statements[index])),
            _ => BodyWalker.ChildrenOf(node).Any(ContainsAwait),
        };
    }
}