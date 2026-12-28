using Mist.ProgramAnalysis.Content;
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
    public static string? NotALocation(Expression expression, IMistType? self = null)
    {
        if(PackedComponents.Root(expression, self) is not null)
        {
            return "a packed field";
        }

        return SourcePlace.Of(expression) switch
        {
            _ when UnknownViewReferences.CopyOf(expression) is { } copy => copy,
            { Local: not null } or { Backing: not null } or { Self: true } or { Site: ElementReadExpression } => null,
            { Field: not null, ValueHolder: { } receiver } => NotALocation(receiver, self) is { } holder ? $"a field of {holder}" : null,
            { Field: not null } or { ReturnsRef: true } => null,
            { Call.Method: { } method } => $"the result of '{method.Name}'",
            { Call: not null } => "the result of a call",
            { Property: { } property } => $"property '{property.Name}'",
            { Extension: { } property } => $"extension property '{property.Name}'",
            { Index: { Indexer: not null } index } => $"the indexer of '{TypeDisplay.Mist(index.Receiver.Type)}'",
            { Index: { } index } when Indexability.IsRange(index.Index.Type) => "a slice",
            { Index: { } index, IntrinsicElement: var holds } => holds ? null : $"an element of '{TypeDisplay.Mist(index.Receiver.Type)}'",
            { Recovery: true, Site: not MemberAccessExpression } => null,
            { Site: FlagReadExpression read } => $"a flag of '{TypeDisplay.Mist(read.FlagsType)}'",
            { Site: ImplicitConversionExpression { Operator: null } conversion } => NotALocation(conversion.Operand, self),
            { Site: SpreadSourceExpression source } => NotALocation(source.Operand, self) ?? "a computed value",
            { Site: SpreadSourceReadExpression read } => NotALocation(read.Source, self),
            { Site: LiteralExpression } => "a literal",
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
        if(PackedComponents.Written(target) is { } packed)
        {
            return packed is MemberAccessExpression access && CopiedHolder(false, access.Receiver) is { } copied
                ? $"a {(access.Member is PropertyResult ? "property" : "field")} of {copied}"
                : null;
        }

        return SourcePlace.Of(target) switch
        {
            _ when(UnknownViewReferences.CopyOf(target) ?? UnknownViewPlaces.CopyAssigned(target)) is { } copy => copy,
            { WriteThrough: not null } or { Property: not null, Receiver: null } or { Extension: not null } or { Indexer.Modifiers.IsRef: true } => null,
            { Site: SpreadExpression spread } => NotAssignable(spread.Operand),
            { Property: { } property, Receiver: { } receiver }
                => CopiedHolder(property.Modifiers.IsStatic, receiver) is { } holder ? $"a property of {holder}" : null,
            { Index: { Indexer: not null } index } => CopiedHolder(isStatic: false, index.Receiver) is { } holder ? $"the indexer of {holder}" : null,
            { Index: { } index } when !Indexability.IsRange(index.Index.Type) && !IsText(index.Receiver.Type) => null,
            { Site: TypeReferenceExpression { ReferencedType: TypeParameter { IsDependent: true } dependent } } => $"dependent parameter '{dependent.Name}'",
            { Site: TypeReferenceExpression type } => $"the type '{TypeDisplay.Mist(type.ReferencedType)}'",
            { Site: TypeLiteralExpression type } => $"the type '{TypeDisplay.Mist(type.ReferencedType)}'",
            { Site: ThisExpression receiver } when !OwnedTypes.IsValue(Requirement.Unrefined(receiver.Type)) => "'this'",
            { Site: TupleLiteralExpression } => "a tuple literal",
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
        return SourcePlace.Of(target).WriteThrough;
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
        return SourcePlace.HoldsElements(receiver);
    }
}