using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private static bool TryEmitDropPropertyStore(AssignmentExpression assignment, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var target = assignment.Target;
        if(assignment.IsCoalescing || target is not (PropertyReferenceExpression or MemberAccessExpression { Receiver: ThisExpression })
            || AsyncAccessors.Member(target) is not Property property || !TrackedPropertyEmitter.Replaces(property)
            || LifetimeLowering.FlagOf(property) is not { } flag || BackingStorage.DeclaredField(property) is null)
        {
            return false;
        }

        // The setter cannot see this Drop body's path-dependent handoff flag.
        if(ConstructionLowering.TracksPropertyStorage(property))
        {
            EmitPropertyStorageStore(assignment, target, property, writer, diagnostics, replace: true, flag: flag);
            writer.Append(".Value");
        }
        else
        {
            var value = new CSharpWriter();
            EmitEntering(assignment.Value, target.Type, value, diagnostics);
            var take = Operands.Unwrapped(assignment.Value) is ReplaceExpression { IsTake: true };
            writer.Append(ReplacementStore(ConstructorSlot(target, property, diagnostics), value.ToString(), target.Type, flag, take));
        }

        return true;
    }
}