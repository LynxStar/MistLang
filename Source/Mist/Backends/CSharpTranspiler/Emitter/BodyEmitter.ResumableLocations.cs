using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    internal static bool ReplaysHeldPatternLocation(Expression location)
    {
        // The selected payload stays in the switch's private owner, so reacquiring its address repeats no effects.
        return !blockingAwaits && LocalNames.HasPatternLocations
            && LenderStorage.Of(LocationOperand(location)) is { RequiresSelection: false, Place.Root: LocalVariable binding }
            && LocalNames.ReplaysHeldField(binding);
    }

    internal static bool ReplaysLocalCallLocation(Expression location, IEnumerable<Expression> following)
    {
        return !blockingAwaits && (CanReplayLocalLocation(location)
            || LenderStorage.Of(location) is { RequiresSelection: false, Place.Root: LocalVariable { IsRef: false } })
            && following.Any(ContainsAwait);
    }

    internal static bool CanReplayLocalLocation(Expression location)
    {
        var source = LocationOperand(location);
        if(StoredPayloadRoot(source) is not null)
        {
            return !blockingAwaits;
        }

        if(LenderStorage.Of(source, WritableField) is not { RequiresSelection: false, Place.Root: LocalVariable root }
            || NeedsWritableTemporary(source))
        {
            return false;
        }

        var stableRoot = LocalNames.StablePatternLocation(root) is not null || LocalNames.HasCell(root);
        return stableRoot || (source is LocalReferenceExpression reference && AsyncOptionalPayload(reference)
            && AsyncOptionalLoanName(root) is not null);
    }

    private static ResultPropagationExpression? StoredPayloadRoot(Expression location)
    {
        return Operands.Unwrapped(location) switch
        {
            ResultPropagationExpression propagation when ResultPayloads.HasLocation(propagation) => propagation,
            MemberAccessExpression { IsConditional: false, Member: FieldResult { Field.Modifiers.IsStatic: false }, Receiver: var receiver }
                when OwnedTypes.IsValue(Requirement.Unrefined(receiver.Type)) => StoredPayloadRoot(receiver),
            _ => null,
        };
    }

    internal static bool ReplaysPayload(Expression receiver, IReadOnlyList<Expression> following)
    {
        var source = LocationOperand(receiver);
        return (StoredPayloadRoot(source) is not null || (LenderStorage.Of(source)?.Place.Root is LocalVariable lease && LocalNames.ReplaysLocation(lease)))
            && CanReplayLocalLocation(source) && following.Any(ContainsAwait);
    }

    internal static Expression? ResumableCallLocation(Expression location, IEnumerable<Expression> following)
    {
        return !blockingAwaits && ResumableLocationRoot(location) is { } root && following.Any(ContainsAwait) ? root : null;
    }

    internal static bool CanCaptureBorrowedLocation(Expression location)
    {
        return LenderStorage.Of(LocationOperand(location), WritableField) is not null && !NeedsWritableTemporary(location);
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
                => TypeNameEmitter.IsHeldByReference(TypeNameEmitter.Closed(owner.Type)) ? location : ResumableLocationRoot(owner),
            _ => SameValueConversion(location) is { } inner ? ResumableLocationRoot(inner) : null,
        };
    }

    private static CapturedLocation CaptureLocationRoot(Expression root, bool readOnly, DiagnosticBag diagnostics)
    {
        if(StaticLocationField(root) is { } field)
        {
            return CaptureStaticLocation(root, field, readOnly, diagnostics);
        }

        if(root is MemberAccessExpression member)
        {
            var saved = $"({RenderAt(member.Receiver, CoalescePrecedence + 1, diagnostics)} ?? throw new {TypeNames.Of("System.NullReferenceException")}())";
            return new CapturedLocation(saved, member.Receiver, storage => storage);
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
        return new CapturedLocation(writer.ToString(), root, storage => $"{storage}.Array[{storage}.Index]");
    }

    private static CapturedLocation CaptureStaticLocation(Expression root, Field field, bool readOnly, DiagnosticBag diagnostics)
    {
        var receiver = (WrittenStatic.Of(root) as MemberAccessExpression)?.Receiver;
        if(RuntimeStaticCopy(WrittenStatic.Of(root)) is not { } route)
        {
            var direct = capture();
            return new CapturedLocation(direct.Saved, root, direct.Restore);
        }

        var condition = route.Condition(diagnostics);
        var matches = TemporaryName();
        var copied = default(StaticLocationCapture);
        var original = default(StaticLocationCapture);
        route.EmitAlternatives(isCopy =>
        {
            if(isCopy)
            {
                copied = capture();
            }
            else
            {
                original = capture();
            }
        });

        // Only the chosen holder is initialized before the await, and its presence remembers the closing.
        var saved = $"({condition} switch {{ var {matches} => (Copy: {matches} ? {copied.Saved} : {copied.Absent}, "
            + $"Original: {matches} ? {original.Absent} : {original.Saved}) }})";
        return new CapturedLocation(saved, root, storage =>
            $"({storage}.Copy is not null ? ref {copied.Restore($"{storage}.Copy!")} : ref {original.Restore($"{storage}.Original!")})");

        StaticLocationCapture capture()
        {
            if(HeldTarget(field, receiver) is { } target)
            {
                return new StaticLocationCapture(Holder(target, receiver, diagnostics), "null",
                    storage => $"{storage}.{IdentifierSpelling.Of(field.Name)}");
            }

            var address = RenderBoundLocation(root, readOnly: true, diagnostics);
            var access = readOnly ? address : RenderBoundLocation(root, readOnly, diagnostics);
            return new StaticLocationCapture($"{TypeNames.Of("System.Runtime.CompilerServices.Unsafe")}.IsNullRef(in {address})", "(bool?)null", _ => access);
        }
    }

    private static string BindResumableLocation(Expression location, Expression root, bool readOnly, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var saved = CaptureLocationRoot(root, readOnly, diagnostics);
        var storage = TemporaryName();
        writer.WriteLine($"var {storage} = {saved.Value};");
        return saved.Restore(location, storage, readOnly, diagnostics);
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

    private readonly record struct StaticLocationCapture(string Saved, string Absent, Func<string, string> Restore);

    private sealed record CapturedLocation(string Value, Expression Operand, Func<string, string> Access)
    {
        public string Restore(Expression location, string storage, bool readOnly, DiagnosticBag diagnostics)
        {
            using var restored = new BoundCallScope(new() { [Operand] = Access(storage) });
            return RenderBoundLocation(location, readOnly, diagnostics);
        }
    }
}