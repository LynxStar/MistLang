using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    [ThreadStatic]
    private static StaticCopySelection? staticCopySelection;

    private static bool SelectedStaticCopy(Expression? receiver)
    {
        return Selection(receiver)?.Copied == true;
    }

    private static StaticCopySelection? Selection(Expression? receiver)
    {
        for(var selection = staticCopySelection; selection is not null; selection = selection.Previous)
        {
            if(ReferenceEquals(selection.Receiver, receiver))
            {
                return selection;
            }
        }

        return null;
    }

    private static RuntimeCopy? RuntimeStaticCopy(Expression expression)
    {
        if(staticCopy is null)
        {
            return null;
        }

        var (receiver, declaring) = expression switch
        {
            InvocationExpression { Method: { Modifiers: { IsStatic: true, IsIntrinsic: false } } method, Receiver: MemberAccessExpression access }
                => (access.Receiver, method.DeclaringType),
            FunctionReferenceExpression { Method: { Modifiers: { IsStatic: true, IsIntrinsic: false } } method } group
                => (group.Receiver, method.DeclaringType),
            MemberAccessExpression { Member: FieldResult { Field: { Modifiers: { IsStatic: true, IsIntrinsic: false } } field } } access
                => (access.Receiver, field.DeclaringType ?? field.StorageSource?.DeclaringType),
            MemberAccessExpression { Member: PropertyResult { Property: { Modifiers: { IsStatic: true, IsIntrinsic: false }, ProjectedParameter: null } property } } access
                => (access.Receiver, property.DeclaringType),
            _ => (null, null),
        };

        return receiver is TypeReferenceExpression reference && Selection(reference) is null
            && CopyMatch(declaring, reference) is { Comparisons.Count: > 0 } match
            ? new RuntimeCopy(reference, match)
            : null;
    }

    private static RuntimeCopy? RuntimeStaticOperation(Expression expression)
    {
        return RuntimeStaticCopy(expression switch
        {
            AssignmentExpression { Target: MemberAccessExpression } assignment => assignment.Target,
            CompoundAssignmentExpression { Target: MemberAccessExpression } compound => compound.Target,
            _ => expression,
        });
    }

    private static IEnumerable<SlotCapture> StaticDispatchCaptures(Expression expression)
    {
        return RuntimeStaticCopy(expression) is { } route ? ClosingCaptures(route.Receiver.ReferencedType) : [];
    }

    internal static bool BranchesForUnitCall(InvocationExpression call)
    {
        return OptionalUnion.IsVoid(call.Method?.ReturnType ?? call.Type) && RuntimeStaticCopy(call) is not null;
    }

    private static bool EmitStaticUnitCall(Expression expression, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(expression is not InvocationExpression call || !BranchesForUnitCall(call) || RuntimeStaticCopy(call) is not { } route)
        {
            return false;
        }

        writer.WriteLine($"if ({route.Condition(diagnostics)})");
        route.EmitAlternatives(copied =>
        {
            if(!copied)
            {
                writer.WriteLine("else");
            }

            using(writer.Block())
            {
                using var bound = BindAtStatement(call, writer, diagnostics);
                EmitStatementCall(call, () =>
                {
                    writer.Write("");
                    EmitExpression(call, writer, diagnostics);
                    writer.Append(";");
                    writer.AppendLine();
                }, writer);
            }
        });
        return true;
    }

    private static bool EmitStaticDispatch(Expression expression, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(expression is FunctionReferenceExpression || RuntimeStaticOperation(expression) is not { } route)
        {
            return false;
        }

        var location = expression is MemberAccessExpression { Member: FieldResult { Field.Modifiers.IsReadonly: false } }
            or InvocationExpression { Signature.Modifiers.IsRef: true };
        route.EmitChoice(location, () => EmitDirect(expression, writer, diagnostics), writer, diagnostics);
        return true;
    }

    internal static string? StaticGroupDispatch(FunctionReferenceExpression group, Func<string> render, DiagnosticBag diagnostics)
    {
        if(RuntimeStaticCopy(group) is not { } route)
        {
            return null;
        }

        var writer = new CSharpWriter();
        route.EmitChoice(false, () => writer.Append(render()), writer, diagnostics);
        return writer.ToString();
    }

    private sealed record RuntimeCopy(TypeReferenceExpression Receiver, StaticHolders.CopyMatch Match)
    {
        public string Condition(DiagnosticBag diagnostics)
        {
            return string.Join(" && ", Match.Comparisons.Select(pair => StaticHolders.ValuesEqual(
                pair.Slot, read(pair.Supplied), read(pair.Expected))));

            string read(IMistType value)
            {
                return SlotValue(value, diagnostics)
                    ?? EmissionDiagnostics.Fallback("slot value", Receiver.ReferencedType.Name, "default");
            }
        }

        public void EmitChoice(bool location, Action emit, CSharpWriter writer, DiagnosticBag diagnostics)
        {
            var prefix = location ? "ref " : "";
            writer.Append($"({Condition(diagnostics)}");
            EmitAlternatives(copied =>
            {
                writer.Append(copied ? $" ? {prefix}" : $" : {prefix}");
                emit();
            });
            writer.Append(")");
        }

        public void EmitAlternatives(Action<bool> emit)
        {
            // An assignment in one C# branch cannot settle a capture for the other branch.
            var before = settled;
            settled = before is null ? null : new HashSet<SlotCapture>(before, ReferenceEqualityComparer.Instance);
            var copiedSettled = settled;
            try
            {
                using var copied = new StaticCopySelection(Receiver, copied: true);
                emit(true);
            }
            finally
            {
                settled = before;
            }

            using(new StaticCopySelection(Receiver, copied: false))
            {
                emit(false);
            }

            if(copiedSettled is not null)
            {
                settled?.IntersectWith(copiedSettled);
            }
        }
    }

    private sealed class StaticCopySelection : IDisposable
    {
        public StaticCopySelection(Expression receiver, bool copied)
        {
            Receiver = receiver;
            Copied = copied;
            Previous = staticCopySelection;
            staticCopySelection = this;
        }

        public Expression Receiver { get; }

        public bool Copied { get; }

        public StaticCopySelection? Previous { get; }

        public void Dispose()
        {
            staticCopySelection = Previous;
        }
    }
}