using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    [ThreadStatic]
    private static Dictionary<Statement, List<(string Temp, string Flag, IMistType Type)>>? ownStatement;

    private static void HoldOwnStatement(Statement statement, IReadOnlyList<(string Temp, string Flag, IMistType Type)> lent)
    {
        if(statement is not LocalDeclarationStatement)
        {
            return;
        }

        var replaced = LentValues.Once(statement, LifetimeLowering.Active.Ownership).OfType<ReplaceExpression>()
            .Select(LifetimeLowering.LentAt).OfType<(string Temp, string Flag)>().Select(held => held.Flag).ToHashSet();
        if(lent.Where(value => replaced.Contains(value.Flag)).ToList() is { Count: > 0 } ending)
        {
            (ownStatement ??= new(ReferenceEqualityComparer.Instance))[statement] = ending;
        }
    }

    private static void EndOwnStatement(Statement statement, CSharpWriter writer)
    {
        if(ownStatement is null || !ownStatement.Remove(statement, out var ending))
        {
            return;
        }

        foreach(var (temp, flag, type) in ending)
        {
            writer.WriteLine($"if ({flag})");
            using(writer.Block())
            {
                writer.WriteLine($"{flag} = false;");
                writer.WriteLine(DropInsertion.EndChain(temp, type, blockingAwaits));
            }
        }
    }

    private static void EmitScoped(Block block, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var held = EnteredOwners(block, writer);
        EmitWrapped(held, 0, () => EmitStatements(block.Statements, 0, writer, diagnostics), writer);
    }

    /// <summary>
    /// The old value and the holder's flag are read after the stored value is made, since making it may have
    /// moved the old value away or replaced it, and the old value is released after the store, so a release
    /// that throws leaves the holder owning only the new one. A take ends its receiver's old value before its store (ownership-v3
    /// Requirement 8.4), and a location no flag guards ends only what it held, so a field's first store ends nothing.
    /// </summary>
    private static bool EmitReplacing(Statement statement, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(statement is not ExpressionStatement { Expression: AssignmentExpression { IsCoalescing: false } assignment })
        {
            return false;
        }

        var (owner, release) = LifetimeLowering.Active.Replaced(assignment) is var (planned, owed) ? (planned, owed)
            : assignment.Target is LocalReferenceExpression { Local: var kept } && LifetimeLowering.IsReleasedAtExit(kept) ? (null, LifetimeRelease.AtExit)
            : TaskReleases.HeldField(assignment.Target) is { } field && !LifetimeLowering.Active.Covers(field) && !FirstStored(assignment) ? (null, LifetimeRelease.AtExit)
            : ((object?)null, LifetimeRelease.None);

        if(release is LifetimeRelease.None)
        {
            return false;
        }

        if(assignment.Target is IndexExpression or ElementReadExpression)
        {
            writer.Write(StatementLead(assignment));
            EmitReplacingExpression(assignment, owner, release, writer, diagnostics);
            writer.Append(";");
            writer.AppendLine();
            return true;
        }

        var target = SpilledTarget(assignment.Target, writer, diagnostics);
        var old = TemporaryName();
        var made = TemporaryName();
        var flag = LifetimeLowering.Replacing(owner);

        EmitSequenced(assignment.Value, $"{TypeNameEmitter.Emit(assignment.Target.Type)} {made} = ", writer, diagnostics, slot: assignment.Target.Type);
        writer.WriteLine($"var {old} = {target};");

        var held = release is LifetimeRelease.Guarded || flag is not null ? TemporaryName() : null;
        if(held is not null)
        {
            writer.WriteLine($"var {held} = {flag ?? "false"};");
        }

        var ending = EndedValues.Whole(assignment, LifetimeLowering.Active.Member) is { Count: > 0 } parts ? string.Join(" ", parts.Select(part => WholePart(old, part.Slot, part.Guard)))
            : owner is null && TaskReleases.HeldField(assignment.Target) is not null ? ReleasedField(old, assignment.Target.Type)
            : LifetimeLowering.Active.Overwrite(assignment) is EndGuard.Null ? $"if ({old} is not null) {{ {DropInsertion.EndChain(old, assignment.Target.Type, blockingAwaits)} }}"
            : DropInsertion.EndChain(old, assignment.Target.Type, blockingAwaits);
        var take = Exchanges.TakeOf(assignment) is not null;

        if(take && flag is not null)
        {
            writer.WriteLine($"{flag} = false;");
        }

        if(take)
        {
            EmitGuarded(held, ending, writer);
        }

        writer.WriteLine($"{target} = {made};");
        if(flag is not null)
        {
            writer.WriteLine($"{flag} = true;");
        }

        if(!take)
        {
            EmitGuarded(held, ending, writer);
        }

        return true;
    }

    private static bool FirstStored(AssignmentExpression assignment)
    {
        return LifetimeLowering.Active.Member is Constructor constructor && EndedValues.StoreOf(constructor, assignment) is ConstructorStore.First;
    }

    private static string WholePart(string old, InstanceStorage slot, EndGuard guard)
    {
        var held = $"{old}.{BackingStorage.Slot(slot)}";
        var ending = TaskResult.Awaits(slot.Type) ? ReleasedField(held, slot.Type) : DropInsertion.EndChain(held, slot.Type, blockingAwaits);
        return guard is EndGuard.Null ? $"if ({held} is not null) {{ {ending} }}" : ending;
    }

    private static string SpilledTarget(Expression target, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(target is MemberAccessExpression { Member: FieldResult or PropertyResult, Receiver: var receiver } access && !Named(receiver) && !ThisTiers.IsValue(receiver.Type))
        {
            var holder = TemporaryName();
            writer.WriteLine($"var {holder} = {Render(receiver, diagnostics)};");
            return $"{holder}.{IdentifierSpelling.Of(access.MemberName)}";
        }

        return target is LocalReferenceExpression reference ? Spelled(reference) : Render(target, diagnostics);
    }

    private static bool Named(Expression receiver)
    {
        return receiver is LocalReferenceExpression or ThisExpression or FieldReferenceExpression or TypeReferenceExpression
            || (receiver is MemberAccessExpression { Member: FieldResult, Receiver: var holder } && Named(holder));
    }

    private static void EmitReplacingExpression(AssignmentExpression assignment, object? owner, LifetimeRelease release, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var target = assignment.Target is LocalReferenceExpression reference ? Spelled(reference) : Render(assignment.Target, diagnostics);
        var flag = LifetimeLowering.Replacing(owner);

        if(owner is not null && flag is null && release is LifetimeRelease.Guarded)
        {
            writer.Append($"{target} = ");
            EmitEntering(assignment.Value, assignment.Target.Type, writer, diagnostics);
            return;
        }

        var old = TemporaryName();
        writer.Append($"MistOwnership.Replaced(ref {target}, ");
        EmitEntering(assignment.Value, assignment.Target.Type, writer, diagnostics);
        var ending = DropInsertion.EndChain(old, assignment.Target.Type, blocking: true);
        writer.Append(flag is null ? $", static {old} => {{ {ending} }})" : $", ref {flag}, static {old} => {{ {ending} }})");
    }
}