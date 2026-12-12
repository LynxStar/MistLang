using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    internal static Expression? ResumableReceiverLocation(InvocationExpression call, Expression receiver)
    {
        return !blockingAwaits && call.Arguments.Any(ContainsAwait) ? ResumableLocationRoot(receiver) : null;
    }

    private static Expression? ResumableLocationRoot(Expression location)
    {
        return location switch
        {
            IndexExpression { Indexer: null, Slice: null } index
                when Indexability.ArrayElement(Requirement.Unrefined(TypeNameEmitter.Closed(index.Receiver.Type))) is not null
                    && !Indexability.IsRange(index.Index.Type) => index,
            MemberAccessExpression { IsConditional: false, Member: FieldResult { Field.Modifiers.IsStatic: false }, Receiver: var owner }
                => TypeNameEmitter.IsReferenceKind(TypeNameEmitter.Closed(owner.Type)) ? location : ResumableLocationRoot(owner),
            _ => SameValueConversion(location) is { } inner ? ResumableLocationRoot(inner) : null,
        };
    }

    private static string CaptureLocationRoot(Expression root, DiagnosticBag diagnostics)
    {
        if(root is MemberAccessExpression field)
        {
            return $"({RenderAt(field.Receiver, CoalescePrecedence + 1, diagnostics)} ?? throw new global::System.NullReferenceException())";
        }

        var index = (IndexExpression)root;
        var writer = new CSharpWriter();
        writer.Append(IndexerLocations.CaptureArray());
        writer.Append("(");
        EmitExpression(index.Receiver, writer, diagnostics);
        writer.Append(", ");
        EmitEntering(index.Index, index.ParameterType, writer, diagnostics);
        writer.Append(")");
        return writer.ToString();
    }

    private static string RestoreLocation(Expression location, Expression root, string storage, bool readOnly, DiagnosticBag diagnostics)
    {
        var (operand, replacement) = root is MemberAccessExpression field
            ? (field.Receiver, storage)
            : (root, $"{storage}.Array[{storage}.Index]");
        using var restored = new BoundCallScope(new() { [operand] = replacement });
        return RenderBoundLocation(location, readOnly, diagnostics);
    }

    private static string BindResumableLocation(Expression location, Expression root, bool readOnly, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var saved = CaptureLocationRoot(root, diagnostics);
        var storage = TemporaryName();
        writer.WriteLine($"var {storage} = {saved};");
        return RestoreLocation(location, root, storage, readOnly, diagnostics);
    }
}