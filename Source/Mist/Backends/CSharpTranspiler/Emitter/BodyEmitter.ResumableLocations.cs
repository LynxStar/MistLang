using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    internal static Expression? ResumableCallLocation(Expression location, IEnumerable<Expression> following)
    {
        return !blockingAwaits && ResumableLocationRoot(location) is { } root && following.Any(ContainsAwait) ? root : null;
    }

    private static Expression? ResumableLocationRoot(Expression location)
    {
        return location switch
        {
            IndexExpression { Indexer: null, Slice: null } index
                when Indexability.ArrayElement(Requirement.Unrefined(TypeNameEmitter.Closed(index.Receiver.Type))) is not null
                    && !Indexability.IsRange(index.Index.Type) => index,
            _ when StaticLocationField(location) is not null => location,
            MemberAccessExpression { IsConditional: false, Member: FieldResult { Field.Modifiers.IsStatic: false }, Receiver: var owner }
                => TypeNameEmitter.IsReferenceKind(TypeNameEmitter.Closed(owner.Type)) ? location : ResumableLocationRoot(owner),
            _ => SameValueConversion(location) is { } inner ? ResumableLocationRoot(inner) : null,
        };
    }

    private static string CaptureLocationRoot(Expression root, bool readOnly, DiagnosticBag diagnostics)
    {
        if(StaticLocationField(root) is { } fieldStorage)
        {
            var receiver = (root as MemberAccessExpression)?.Receiver;
            return HeldOwner(fieldStorage, receiver) is { } owner
                ? Holder(owner, receiver, diagnostics)
                // Taking the address triggers type initialization without copying the field or retaining a reference.
                : $"global::System.Runtime.CompilerServices.Unsafe.IsNullRef(in {RenderBoundLocation(root, readOnly: true, diagnostics)})";
        }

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
        if(readOnly)
        {
            writer.Append(", readOnly: true");
        }

        writer.Append(")");
        return writer.ToString();
    }

    private static string RestoreLocation(Expression location, Expression root, string storage, bool readOnly, DiagnosticBag diagnostics)
    {
        var (operand, replacement) = root switch
        {
            _ when StaticLocationField(root) is { } field
                => (root, HeldOwner(field, (root as MemberAccessExpression)?.Receiver) is null
                    ? RenderBoundLocation(root, readOnly, diagnostics)
                    : $"{storage}.{IdentifierSpelling.Of(field.Name)}"),
            MemberAccessExpression member => (member.Receiver, storage),
            _ => (root, $"{storage}.Array[{storage}.Index]"),
        };
        using var restored = new BoundCallScope(new() { [operand] = replacement });
        return RenderBoundLocation(location, readOnly, diagnostics);
    }

    private static string BindResumableLocation(Expression location, Expression root, bool readOnly, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var saved = CaptureLocationRoot(root, readOnly, diagnostics);
        var storage = TemporaryName();
        writer.WriteLine($"var {storage} = {saved};");
        return RestoreLocation(location, root, storage, readOnly, diagnostics);
    }

    private static Field? StaticLocationField(Expression root)
    {
        return root switch
        {
            FieldReferenceExpression { Field: { Modifiers.IsStatic: true } field } => field,
            MemberAccessExpression { IsConditional: false, Receiver: TypeReferenceExpression, Member: FieldResult { Field: { Modifiers.IsStatic: true } field } } => field,
            _ => null,
        };
    }
}