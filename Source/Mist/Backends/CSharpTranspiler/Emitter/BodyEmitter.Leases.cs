using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private static void EmitFor(ForStatement loop, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(loop.Initializer is LocalDeclarationStatement declaration)
        {
            var awaitFollows = AwaitPrecedesRead(declaration, new object?[] { loop.Condition, loop.Iterator, loop.Body }.OfType<object>(), repeated: true);
            var lease = StructLeases.Of(declaration.Local, LifetimeLowering.Active.Tiers, addressable: true, asynchronous: false);
            var release = DropInsertion.ReleaseOf(declaration, LifetimeLowering.Active);
            if(lease != StructLease.AsDeclared || release != LifetimeRelease.None)
            {
                using(writer.Block())
                {
                    if(release == LifetimeRelease.None)
                    {
                        EmitLocalDeclaration(declaration, writer, diagnostics, awaitFollows);
                        EmitLoop(loop, initialized: true, writer, diagnostics);
                    }
                    else
                    {
                        var guard = LifetimeLowering.Declare(declaration, release, writer, diagnostics, awaitFollows);
                        EmitWrapped([(guard, Released(LocalNames.Of(declaration.Local), declaration.Local.Type))],
                            0, () => EmitLoop(loop, initialized: true, writer, diagnostics), writer);
                    }
                }

                return;
            }
        }

        EmitLoop(loop, initialized: false, writer, diagnostics);
    }

    private static void EmitLocalDeclaration(
        LocalDeclarationStatement declaration, CSharpWriter writer, DiagnosticBag diagnostics, bool awaitFollows)
    {
        var local = declaration.Local;
        var tiers = LifetimeLowering.Active.Tiers;
        var lease = StructLeases.Of(local, tiers, addressable: true, asynchronous: false);
        var locationPlan = default(LentLocation);
        if(lease is StructLease.Location or StructLease.ReadonlyLocation)
        {
            if(declaration.Initializer is { } source)
            {
                locationPlan = PlanLocation(source, local.Type);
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
        using var hoisted = EmitHoisted(UnitHoisting.Plan(declaration.Initializer, location: location, readOnly: readOnly), writer, diagnostics);
        var keyword = lease switch
        {
            StructLease.Location => "ref ",
            StructLease.ReadonlyLocation => "ref readonly ",
            StructLease.AsDeclared => RefKeywords.For(local.IsRef, local.IsReadonly),
            _ => "",
        };

        writer.Write($"{keyword}{TypeNameEmitter.EmitInferable(local.Type)} {LocalNames.Of(local)}");
        if(declaration.Initializer is { } initializer)
        {
            writer.Append(keyword.Length == 0 ? " = " : " = ref ");
            var clones = CloneDemand.Clones ?? FlowGraphs.Shared.Clones;
            if(location)
            {
                EmitLocation(initializer, locationPlan, writer, diagnostics, readOnly);
            }
            else if(LentCopies.Lease(lease, declaration, clones) is { } copy)
            {
                var counter = 0;
                writer.Append(StructCopyEmitter.Copy(RenderAt(initializer, PostfixPrecedence, diagnostics), copy, clones, ref counter));
            }
            else
            {
                EmitCoerced(initializer, local.Type, writer, diagnostics);
            }
        }

        writer.Append(";");
        writer.AppendLine();
        if(local.IsDiscard)
        {
            writer.WriteLine($"_ = {LocalNames.Of(local)};");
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
        var resumed = repeated
            ? nodes.Exists(ContainsAwait) ? nodes : []
            : nodes.SkipWhile(node => !ContainsAwait(node));
        return resumed.Any(node => BodyWalker.DescendantsAndSelf(node)
            .Any(found => found is LocalReferenceExpression reference && ReferenceEquals(reference.Local, declaration.Local)));
    }

    private static bool ContainsAwait(object node)
    {
        return node switch
        {
            LambdaExpression or LocalFunctionStatement or AsyncBlockExpression or AsyncExpression { IsLift: true } => false,
            Expression expression when CompletesPromoted(expression) || TaskResult.Dropped(expression) is not null => true,
            ExpressionStatement statement when DropInsertion.IsDiscardedTask(statement.Expression) => true,
            LocalDeclarationStatement declaration when TaskResult.Awaits(declaration.Local.Type)
                && DropInsertion.ReleaseOf(declaration, LifetimeLowering.Active) is not LifetimeRelease.None => true,
            TupleDeconstructionStatement tuple when tuple.Targets.Any(target => TaskResult.Awaits(target.Type)
                && LifetimeLowering.Active.ReleaseOf(target) is not LifetimeRelease.None) => true,
            _ => BodyWalker.ChildrenOf(node).Any(ContainsAwait),
        };
    }
}