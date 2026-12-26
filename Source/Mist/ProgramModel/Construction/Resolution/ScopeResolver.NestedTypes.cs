using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Resolution;

internal sealed partial class ScopeResolver
{
    /// <summary>
    /// A nested type reached through a written instantiation is carried under it as a member's declared
    /// type is, so a local written this way and one inferred from a call along the same path hold one
    /// type. A generic last segment is enclosed by its declaring type as the path to it closes that
    /// type -- the instantiation written, or the base it was reached through.
    /// </summary>
    internal IMistType ResolveNestedGeneric(
        QualifiedIdentifierNode outer,
        TypeArgumentListNode outerArgs,
        QualifiedIdentifierNode nested,
        TypeArgumentListNode? typeArgs,
        Scope scope,
        Storm.Runtime.SyntaxNode node,
        ObjectCreationNestedNode? continuation = null)
    {
        var current = ResolveOuterGeneric(outer, outerArgs, scope, node);
        while(current is not ErrorType)
        {
            current = ResolveNestedSegment(current, nested, typeArgs, scope, node, isQualifier: continuation is not null);
            if(continuation is null)
            {
                break;
            }

            (nested, typeArgs, continuation) = (continuation.Name, continuation.TypeArgs, continuation.Continuation);
        }

        return current;
    }

    internal IMistType ResolveNestedGeneric(
        QualifiedIdentifierNode outer, TypeArgumentListNode outerArgs, ObjectCreationNestedNode nested, Scope scope, Storm.Runtime.SyntaxNode node)
    {
        return ResolveNestedGeneric(outer, outerArgs, nested.Name, nested.TypeArgs, scope, node, nested.Continuation);
    }

    internal IMistType ResolveConstructedReceiver(
        QualifiedIdentifierNode outer, TypeArgumentListNode outerArgs, IReadOnlyList<ConstructedTypeQualifierNode> nested,
        Scope scope, Storm.Runtime.SyntaxNode node)
    {
        var current = ResolveOuterGeneric(outer, outerArgs, scope, node);
        for(var i = 0; i < nested.Count && current is not ErrorType; i++)
        {
            var part = nested[i];
            current = ResolveNestedSegment(current, part.Name, part.TypeArgs, scope, node, isQualifier: i < nested.Count - 1);
        }

        return current;
    }

    private IMistType ResolveOuterGeneric(
        QualifiedIdentifierNode outer, TypeArgumentListNode outerArgs, Scope scope, Storm.Runtime.SyntaxNode node)
    {
        var stem = outer.IDENTIFIERs.Length > 0 ? QualifiedNameHelper.Build(outer) : outer.IDENTIFIER.Lexeme;
        var arity = GetTypeArgumentArity(outerArgs);
        return TryResolveDottedType(stem, outerArgs, arity, scope, node, isQualifier: true, written: outer)
            ?? ResolveGenericQualifier(stem, outerArgs, scope, node, outer);
    }

    private IMistType ResolveNestedSegment(
        IMistType current, QualifiedIdentifierNode part, TypeArgumentListNode? args, Scope scope, Storm.Runtime.SyntaxNode node, bool isQualifier)
    {
        return ResolveNestedPath(current, [part.IDENTIFIER.Lexeme, .. part.IDENTIFIERs.Select(segment => segment.Lexeme)],
            args, scope, node, isQualifier, written: part);
    }

    private static Storm.Runtime.SourceSpan NamePartSpan(QualifiedIdentifierNode name, int index)
    {
        return index == 0 ? name.IDENTIFIER.Span : name.IDENTIFIERs[index - 1].Span;
    }

    /// <summary>
    /// A nested type a value position names bare, closed as <see cref="ResolveNamed"/> closes it in a type position. Inside the
    /// type that declares it the open definition already is that type's own, unless the body is bound away from its declaration
    /// or the name is inherited through a construction of that type first.
    /// </summary>
    public IMistType CloseNamed(TypeResult found, Scope scope, string written, Storm.Runtime.SyntaxNode node)
    {
        var named = found.Type;

        return (found.BaseConstructions is not { Count: > 0 } && IsNamedWithinItsOwner(named, scope)) || EnclosingConstruction(named, scope, written) is not { } enclosing ? named
            : named is TypeAlias alias ? ExpandAlias(alias, null, node, scope)
            : Construct(named, [], scope, enclosing);
    }

    private static bool IsNamedWithinItsOwner(IMistType named, Scope scope)
    {
        for(var current = scope; current is not null; current = current.Parent)
        {
            if(current is CloneScope or ConstructionScope)
            {
                return false;
            }
        }

        for(var around = AccessSite.Of(scope).Owner; around is not null; around = around.DeclaringType)
        {
            if(ReferenceEquals(around, (named as DeclaredType)?.DeclaringType))
            {
                return true;
            }
        }

        return false;
    }

    private IMistType ResolveGenericQualifier(
        string stem, TypeArgumentListNode typeArgs, Scope scope, Storm.Runtime.SyntaxNode node, QualifiedIdentifierNode written)
    {
        var definition = ResolveGenericDefinition(stem, typeArgs, scope, node, unresolvedName: written);

        if(definition is ErrorType)
        {
            return ErrorType.Instance;
        }

        var arguments = BindPack(definition, ResolveTypeArguments(typeArgs, scope, definition), node);
        if(definition is TypeAlias alias)
        {
            return ExpandAlias(alias, arguments, node, scope, isQualifier: true);
        }

        var enclosing = EnclosingConstruction(definition, scope);
        context.ProgramModel.ConstructorConstraintClosures.RecordType(definition, arguments, node, enclosing, scope, isQualifier: true);
        return context.ProgramModel.TypeInterner.GetOrCreateConstructedType(definition, arguments, enclosing);
    }

    private IMistType? TryResolveDottedType(
        string stem, TypeArgumentListNode? typeArgs, int arity, Scope scope, Storm.Runtime.SyntaxNode node,
        bool isQualifier = false, QualifiedIdentifierNode? written = null)
    {
        var lastDot = stem.LastIndexOf('.');
        var name = arity > 0 ? BuildArityName(stem, arity) : stem;
        if(lastDot <= 0
            || scope.Lookup(new LookupRequest(name, MemberVisibility.None, null) { ResolveBase = ResolveBase }) is not NotFoundResult
            || FindByArity(name, stem, arity, scope) is not null)
        {
            return null;
        }

        for(var split = lastDot; split > 0; split = stem.LastIndexOf('.', split - 1))
        {
            if(TryLookupType(stem[..split], scope) is not DeclaredType qualifier)
            {
                continue;
            }

            context.ProgramModel.TypeNamings.Record(qualifier, scope, node);
            var receiver = qualifier switch
            {
                TypeAlias alias => ExpandAlias(alias, null, node, scope, isQualifier: true),
                _ => EnclosingConstruction(qualifier, scope) is { } enclosing ? Construct(qualifier, [], scope, enclosing) : qualifier,
            };
            return ResolveNestedPath(receiver, stem[(split + 1)..].Split('.'), typeArgs, scope, node, isQualifier, written);
        }

        return null;
    }

    private IMistType ResolveNestedPath(
        IMistType current, IReadOnlyList<string> segments, TypeArgumentListNode? typeArgs, Scope scope, Storm.Runtime.SyntaxNode node,
        bool isQualifier = false, QualifiedIdentifierNode? written = null)
    {
        var interner = context.ProgramModel.TypeInterner;
        for(var i = 0; i < segments.Count; i++)
        {
            var name = segments[i];
            var generic = i == segments.Count - 1 && typeArgs is not null;
            var lookupName = generic ? BuildArityName(name, GetTypeArgumentArity(typeArgs)) : name;

            if(TypeMemberLookup.Find(current, LookupRequest.Member(lookupName, MemberVisibility.None, node) with { ResolveBase = ResolveBase })
                    is not TypeResult { Type: DeclaredType member } found)
            {
                var span = written is null ? node.Span : NamePartSpan(written, written.IDENTIFIERs.Length + 1 - segments.Count + i);
                ReportResolutionFailure(ProgramModelDiagnostics.UnresolvedType, node, span, null, new NameValue($"{TypeDisplay.Mist(current)}.{name}"));

                return ErrorType.Instance;
            }

            context.ProgramModel.TypeNamings.Record(member, scope, node);
            var substitution = TypeSubstitution.ForPath(current as ConstructedType, found.BaseConstructions, interner);

            var own = generic ? BindPack(member, ResolveTypeArguments(typeArgs!, scope, member), node) : [];
            var enclosing = substitution.EnclosingInstantiation(member.DeclaringType, interner);

            var precedesLeaf = isQualifier || i < segments.Count - 1;

            if(member is TypeAlias aliasMember)
            {
                current = ExpandAlias(aliasMember, own, node, scope, precedesLeaf, enclosing);
                continue;
            }

            if(generic || enclosing is not null)
            {
                context.ProgramModel.ConstructorConstraintClosures.RecordType(member, own, node, enclosing, scope, isQualifier: precedesLeaf);
            }

            current = generic
                ? interner.GetOrCreateConstructedType(member, own, enclosing)
                : substitution.Apply(member, interner);
        }

        return current;
    }
}