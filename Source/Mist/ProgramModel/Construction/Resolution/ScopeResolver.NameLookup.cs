using System.Collections.Immutable;
using Mist.Common.Diagnostics;
using Mist.Common.Source;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Resolution;

internal sealed partial class ScopeResolver
{
    private bool bindingInheritedTypeDiagnosticArguments;

    // Resolving a bare name is the scopes' own job -- see Scope.Lookup. What remains here
    // are the two callers that need something narrower than a raw symbol: a type reference,
    // which must reject non-types, and a qualification step off a namespace.

    /// <summary>
    /// One qualification step off a namespace. Exposed here so binders have a single resolution
    /// facade to talk to; the semantics are <see cref="Model.ProgramModel.LookupQualified"/>'s.
    /// </summary>
    public LookupResult LookupQualified(string namespaceName, string memberName)
    {
        return context.ProgramModel.LookupQualified(namespaceName, memberName);
    }

    /// <summary>
    /// Requests <see cref="MemberVisibility.None"/>: a type-reference position can never
    /// denote a field, property or method, so members are excluded from consideration rather
    /// than matched and then rejected. Excluding them lets the lookup continue outward, so a
    /// field sharing its name with a type does not mask the type here -- while in an
    /// expression position, where both are legal, the field still wins.
    /// </summary>
    public IMistType ResolveNamedType(string name, Scope scope, Storm.Runtime.SyntaxNode locationNode)
    {
        return ResolveNamedType(name, scope, locationNode, name, typeArguments: null);
    }

    private IMistType ResolveNamedType(
        string name, Scope scope, Storm.Runtime.SyntaxNode locationNode, string stem, TypeArgumentListNode? typeArguments,
        (TypeParameter Receiver, string Slot)? missingSlot = null, QualifiedIdentifierNode? unresolvedName = null)
    {
        // `object` is a SPELLING of unknown rather than a type of its own. Mist's top type is
        // unknown, which the backend lowers to object, and a program naming the C# spelling means the
        // same thing -- so it resolves here rather than failing to find a type nothing declares.
        if(string.Equals(name, "object", StringComparison.Ordinal))
        {
            return UnknownType.Instance;
        }

        var result = scope.Lookup(new LookupRequest(name, MemberVisibility.None, locationNode) { ResolveBase = ResolveBase });

        switch(result)
        {
            case TypeResult typeResult when IsDependentValue(typeResult):
                ReportResolutionFailure(ProgramModelDiagnostics.DependentValueUsedAsType, locationNode, null, new NameValue(name));
                return ErrorType.Instance;

            case TypeResult typeResult:
                if(typeResult.IsFailed)
                {
                    MarkResolutionFailure();
                }

                context.ProgramModel.TypeNamings.Record(typeResult.Type, scope, locationNode);
                return typeResult.Type;

            case AmbiguousResult ambiguous:
                var candidates = ambiguous.Candidates.OfType<TypeResult>().ToArray();
                if(ambiguous.Depth > 0 && candidates.Length > 1)
                {
                    ReportInheritedTypeAmbiguity(stem, typeArguments, candidates, scope, locationNode);
                }
                else
                {
                    ReportResolutionFailure(ProgramModelDiagnostics.AmbiguousIdentifier, locationNode, null, new NameValue(name), MemberResolution.Describe(ambiguous));
                }

                return ErrorType.Instance;

            case NotFoundResult when missingSlot is { } slot:
                ReportResolutionFailure(ProgramModelDiagnostics.UnresolvedAssociatedType, locationNode, null,
                    new NameValue(slot.Receiver.Name), new NameValue(slot.Slot));
                return ErrorType.Instance;

            default:
                var span = unresolvedName is null ? locationNode.Span : UnresolvedQualifierSpan(unresolvedName, scope);
                ReportResolutionFailure(ProgramModelDiagnostics.UnresolvedType, locationNode, span, null, new NameValue(name));
                return ErrorType.Instance;
        }
    }

    private Storm.Runtime.SourceSpan UnresolvedQualifierSpan(QualifiedIdentifierNode written, Scope scope)
    {
        if(written.IDENTIFIERs.Length == 0
            || scope.Lookup(new LookupRequest(written.IDENTIFIER.Lexeme, MemberVisibility.None, null) { ResolveBase = ResolveBase })
                is not NamespaceResult known)
        {
            return written.IDENTIFIER.Span;
        }

        for(var i = 0; i < written.IDENTIFIERs.Length - 1; i++)
        {
            var part = written.IDENTIFIERs[i];
            if(LookupQualified(known.NamespaceName, part.Lexeme) is not NamespaceResult next)
            {
                return part.Span;
            }

            known = next;
        }

        return written.IDENTIFIERs[^1].Span;
    }

    public static bool IsDependentValue(TypeResult? found)
    {
        return found is { Slot: { IsDependent: true, IsPack: false } }
            or { Type: TypeParameter { IsDependent: true, IsPack: false } };
    }

    internal static bool NonconstantAttributeSlot(TypeResult found, Scope scope)
    {
        return IsDependentValue(found) && found.Type is not (LiftedType or ErrorType) && !found.IsFailed && AttributeScope.Contains(scope);
    }

    public bool RefuseOpenAttributeSlot(TypeResult found, Scope scope, Storm.Runtime.SyntaxNode node, string name)
    {
        if(!NonconstantAttributeSlot(found, scope))
        {
            return false;
        }

        ReportResolutionFailure(ProgramModelDiagnostics.DependentValueInAttribute, node, null, new NameValue(name));
        return true;
    }

    public bool RefuseOpenAttributeType(IMistType type, Scope scope, Storm.Runtime.SyntaxNode node)
    {
        if(!AttributeScope.Contains(scope)
            || TypeParameterOccurrences.In(type).FirstOrDefault(parameter => parameter is { IsDependent: true, IsPack: false }) is not { } slot)
        {
            return false;
        }

        ReportResolutionFailure(ProgramModelDiagnostics.DependentValueInAttribute, node, null, new NameValue(slot.Name));
        return true;
    }

    public bool RefuseOpenAttributeProjection(
        LookupResult found, TypeSubstitution substitution, Scope scope, Storm.Runtime.SyntaxNode node)
    {
        return found is PropertyResult { Property.ProjectedParameter: { } parameter }
            && AttributeScope.Contains(scope)
            && RefuseOpenAttributeType(substitution.Apply(parameter, context.ProgramModel.TypeInterner), scope, node);
    }

    private void ReportInheritedTypeAmbiguity(
        string stem, TypeArgumentListNode? typeArguments, TypeResult[] candidates, Scope scope, Storm.Runtime.SyntaxNode node)
    {
        if(bindingInheritedTypeDiagnosticArguments)
        {
            // Each candidate binds its own arguments, so expanding a nested ambiguity would repeat that work at every level.
            MarkResolutionFailure();
            return;
        }

        var types = ImmutableArray.CreateBuilder<SlotValue>(candidates.Length);
        var writtenArguments = WrittenTypeArguments(typeArguments);
        var name = stem + writtenArguments;

        foreach(var candidate in candidates)
        {
            var arguments = typeArguments is null ? [] : BindInheritedTypeDiagnosticArguments(candidate.Type, typeArguments, scope, node);
            if(typeArguments is not null && writtenArguments is null && types.Count == 0)
            {
                name += $"<{string.Join(", ", arguments.Select(TypeDisplay.Mist))}>";
            }

            types.Add(SnapshotInheritedType(candidate, arguments, writtenArguments));
        }

        var sequence = new SequenceValue(SlotKind.Type, types.MoveToImmutable(),
            Separator: candidates.Length == 2 ? " and " : ", ", ItemPrefix: "'", ItemSuffix: "'");
        ReportResolutionFailure(ProgramModelDiagnostics.AmbiguousInheritedType, node, null, new NameValue(name), sequence);
    }

    private IReadOnlyList<IMistType> BindInheritedTypeDiagnosticArguments(
        IMistType candidate, TypeArgumentListNode syntax, Scope scope, Storm.Runtime.SyntaxNode node)
    {
        bindingInheritedTypeDiagnosticArguments = true;
        try
        {
            IReadOnlyList<IMistType> arguments = [];
            context.Diagnostics.Withhold(() => arguments = context.ProgramModel.Discarding(() =>
                BindPack(candidate, ResolveTypeArguments(syntax, scope, candidate), node))).Discard();
            return arguments;
        }
        finally
        {
            bindingInheritedTypeDiagnosticArguments = false;
        }
    }

    private static string? WrittenTypeArguments(TypeArgumentListNode? syntax)
    {
        return syntax is { Origin: ParsedOrigin { Source.Contents: var source }, Span.Length: > 0 }
            && syntax.Span.End <= source.Length ? source[syntax.Span.Start..syntax.Span.End] : null;
    }

    private TypeValue SnapshotInheritedType(TypeResult candidate, IReadOnlyList<IMistType> arguments, string? writtenArguments)
    {
        var interner = context.ProgramModel.TypeInterner;
        var substitution = TypeSubstitution.ForPath(receiver: null, candidate.BaseConstructions, interner);
        var enclosing = substitution.EnclosingInstantiation((candidate.Type as DeclaredType)?.DeclaringType, interner);
        var type = enclosing is null && arguments.Count == 0
            ? candidate.Type
            : interner.GetOrCreateConstructedType(candidate.Type, arguments, enclosing);
        return DiagnosticSnapshot.QualifiedType(type, writtenArguments);
    }
}