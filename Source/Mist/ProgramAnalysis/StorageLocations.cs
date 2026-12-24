using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

/// <summary>
/// Null includes undecided shapes and prior failures: refuse only expressions known to be
/// values rather than storage.
/// </summary>
internal static class StorageLocations
{
    public static string? NotALocation(Expression expression)
    {
        return expression switch
        {
            _ when UnknownViewReferences.CopyOf(expression) is { } copy => copy,
            _ when Packing.PackedConversions.FieldOf(expression) is { } packed
                => $"packed field '{packed.Name}', which shares its storage with the other fields of '{packed.DeclaringType!.Name}'",
            LocalReferenceExpression or FieldReferenceExpression or BackingFieldReferenceExpression or ThisExpression
                or ElementReadExpression or ErrorExpression or UnresolvedExpression or UnboundLambdaExpression or UnboundContextualExpression => null,
            MemberAccessExpression { Member: FieldResult found } access => found.Field.Modifiers.IsStatic || !OwnedTypes.IsValueHolder(access.Receiver.Type)
                ? null
                : NotALocation(access.Receiver) is { } holder ? $"a field of {holder}" : null,
            InvocationExpression { Signature.Modifiers.IsRef: true } => null,
            InvocationExpression { Method: { } method } => $"the result of '{method.Name}'",
            InvocationExpression => "the result of a call",
            PropertyReferenceExpression { Property: var property } => property.Modifiers.IsRef ? null : $"property '{property.Name}'",
            MemberAccessExpression { Member: PropertyResult { Property: var property } } => property.Modifiers.IsRef ? null : $"property '{property.Name}'",
            ExtensionPropertyAccessExpression { Property: var property } => $"extension property '{property.Name}'",
            IndexExpression { Indexer: { } indexer } index => indexer.Modifiers.IsRef ? null : $"the indexer of '{TypeDisplay.Mist(index.Receiver.Type)}'",
            IndexExpression index when Indexability.IsRange(index.Index.Type) => "a slice",
            IndexExpression index => HoldsElements(index.Receiver.Type) ? null : $"an element of '{TypeDisplay.Mist(index.Receiver.Type)}'",
            FlagReadExpression read => $"a flag of '{TypeDisplay.Mist(read.FlagsType)}'",
            ImplicitConversionExpression { Operator: null } conversion => NotALocation(conversion.Operand),
            SpreadSourceExpression source => NotALocation(source.Operand) ?? "a computed value",
            SpreadSourceReadExpression read => NotALocation(read.Source),
            LiteralExpression => "a literal",
            _ => "a computed value",
        };
    }

    /// <summary>
    /// What an assignment's value is judged against. A coalescing assignment fills only the target's absence, so
    /// its value meets the non-void portion. Stage 5 rules that judge an assignment's value ask here.
    /// </summary>
    public static IMistType AssignedType(AssignmentExpression assignment, TypeInterner interner)
    {
        return BorrowedElements.AssignedTarget(assignment.Target, assignment.Value)
            ?? BorrowedElements.CaptureTarget(assignment.Target) ?? (assignment.IsCoalescing ? OptionalLifting.NonVoidPortion(assignment.Target.Type, interner) : assignment.Target.Type);
    }

    /// <summary>
    /// What an assignment cannot write through: a property or indexer is written by its
    /// setter, which <see cref="Rules.AccessorAnalyzer"/> judges, unless it is reached through a struct that
    /// is itself a value, whose copy the write would be lost on.
    /// </summary>
    public static string? NotAssignable(Expression target)
    {
        return target switch
        {
            _ when(UnknownViewReferences.CopyOf(target) ?? UnknownViewPlaces.CopyAssigned(target)) is { } copy => copy,
            _ when ReturnedReference(target) is not null => null,
            MemberAccessExpression access when Packing.PackedConversions.FieldOf(target) is not null
                => NotAssignable(access.Receiver) is { } holder ? $"a field of {holder}" : null,
            _ when Packing.PackedConversions.FieldOf(target) is not null => null,
            PropertyReferenceExpression or ExtensionPropertyAccessExpression or IndexExpression { Indexer.Modifiers.IsRef: true } => null,
            SpreadExpression spread => NotAssignable(spread.Operand),
            MemberAccessExpression { Member: PropertyResult { Property: var property } } access
                => CopiedHolder(property.Modifiers.IsStatic, access.Receiver) is { } holder ? $"a property of {holder}" : null,
            IndexExpression { Indexer: not null } index => CopiedHolder(isStatic: false, index.Receiver) is { } holder ? $"the indexer of {holder}" : null,
            IndexExpression index when !Indexability.IsRange(index.Index.Type) && !IsText(index.Receiver.Type) => null,
            TypeReferenceExpression { ReferencedType: TypeParameter { IsDependent: true } dependent } => $"dependent parameter '{dependent.Name}'",
            TypeReferenceExpression type => $"the type '{TypeDisplay.Mist(type.ReferencedType)}'",
            TypeLiteralExpression type => $"the type '{TypeDisplay.Mist(type.ReferencedType)}'",
            ThisExpression self when !OwnedTypes.IsValue(Requirement.Unrefined(self.Type)) => "'this'",
            TupleLiteralExpression => "a tuple literal",
            _ => NotALocation(target),
        };
    }

    /// <summary>
    /// The property or indexer whose returned reference <paramref name="target"/> writes through. Such a write runs the
    /// getter and never a setter, so whatever judges a write treats it as a call that returns by reference. A Mist member
    /// that is both <c>readonly</c> and <c>ref</c> does not say which of the two is readonly, so it is never written through.
    /// </summary>
    public static string? ReturnedReference(object target)
    {
        return target switch
        {
            PropertyReferenceExpression { Property: var property } when WritesThrough(property.Modifiers) => property.Name,
            MemberAccessExpression { Member: PropertyResult { Property: var property } } when WritesThrough(property.Modifiers) => property.Name,
            IndexExpression { Indexer: { } indexer } when WritesThrough(indexer.Modifiers) => "this[]",
            _ => null,
        };
    }

    private static bool WritesThrough(MemberModifiers modifiers)
    {
        return modifiers is { IsRef: true } and ({ IsReadonly: false } or { ReturnsReadonlyRef: true } or { IsClrProjected: true });
    }

    private static bool IsText(IMistType receiver)
    {
        return Requirement.Unrefined(receiver).FullyQualifiedName == WellKnownTypes.String.FullyQualifiedName;
    }

    private static string? CopiedHolder(bool isStatic, Expression receiver)
    {
        return !isStatic && OwnedTypes.IsValue(Requirement.Unrefined(receiver.Type)) ? NotALocation(receiver) : null;
    }

    public static bool HoldsElements(IMistType receiver)
    {
        return Requirement.Unrefined(receiver) is ConstructedType { Definition.FullyQualifiedName: var name }
            && (name == WellKnownTypes.Array.FullyQualifiedName
                || name == WellKnownTypes.Span.FullyQualifiedName
                || name == WellKnownTypes.ReadOnlySpan.FullyQualifiedName);
    }
}