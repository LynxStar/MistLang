using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private static (Property Property, string Flag)? DropPropertyStore(Expression target)
    {
        // The setter cannot see this Drop body's path-dependent handoff flag.
        return target is PropertyReferenceExpression or MemberAccessExpression { Receiver: ThisExpression }
            && AsyncAccessors.Member(target) is Property property && TrackedPropertyEmitter.Replaces(property)
            && LifetimeLowering.FlagOf(property) is { } flag && BackingStorage.DeclaredField(property) is not null
            ? (property, flag) : null;
    }

    private static (Property Property, string? Flag)? ReplacedPropertyStore(Expression target)
    {
        if(DropPropertyStore(target) is var (stored, flag))
        {
            return (stored, flag);
        }

        return AsyncAccessors.Member(target) is Property property && TrackedPropertyEmitter.Replaces(property) && AbsorbedStorage.Written(target) is not null
            ? (property, null) : null;
    }

    private static bool TryEmitUntrackedPropertyStore(AssignmentExpression assignment, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var target = assignment.Target;
        if(assignment.IsCoalescing || ReplacedPropertyStore(target) is not var (property, flag)
            || ConstructionLowering.TracksPropertyStorage(property))
        {
            return false;
        }

        var value = new CSharpWriter();
        EmitEntering(assignment.Value, target.Type, value, diagnostics);
        var take = Operands.Unwrapped(assignment.Value) is ReplaceExpression { IsTake: true };
        writer.Append(ReplacementStore(ConstructorSlot(target, property, diagnostics), value.ToString(), target.Type, flag, take));
        return true;
    }
}