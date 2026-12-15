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
    /// A nested type reached through a written instantiation: the outer instantiation resolved as any
    /// generic reference is, then each further segment looked up as a nested type on the definition
    /// reached so far and carried under the instantiation -- the same carrying a member's declared type
    /// gets, so a local written this way and one inferred from a call along the same path hold one type.
    /// A generic last segment is constructed over its own arguments, enclosed by its declaring type as the
    /// path to it closes that type -- the instantiation written, or the base it was reached through.
    /// </summary>
    internal IMistType ResolveNestedGeneric(
        QualifiedIdentifierNode outer,
        TypeArgumentListNode outerArgs,
        QualifiedIdentifierNode nested,
        TypeArgumentListNode? typeArgs,
        Scope scope,
        Storm.Runtime.SyntaxNode node)
    {
        var stem = outer.IDENTIFIERs.Length > 0 ? QualifiedNameHelper.Build(outer) : outer.IDENTIFIER.Lexeme;
        var definition = ResolveGenericDefinition(stem, GetTypeArgumentArity(outerArgs), scope, node);

        if(definition is ErrorType)
        {
            return ErrorType.Instance;
        }

        var interner = context.ProgramModel.TypeInterner;
        var arguments = BindPack(definition, ResolveTypeArguments(outerArgs, scope, definition), node);
        IMistType current;

        if(definition is TypeAlias alias)
        {
            current = ExpandAlias(alias, arguments, node, scope, isQualifier: true);
        }
        else
        {
            var enclosing = EnclosingConstruction(definition, scope);
            context.ProgramModel.ConstructorConstraintClosures.RecordType(definition, arguments, node, enclosing, scope, isQualifier: true);
            current = interner.GetOrCreateConstructedType(definition, arguments, enclosing);
        }

        return ResolveNestedPath(current, [nested.IDENTIFIER.Lexeme, .. nested.IDENTIFIERs.Select(segment => segment.Lexeme)],
            typeArgs, scope, node);
    }

    private IMistType? TryResolveDottedType(string stem, TypeArgumentListNode? typeArgs, int arity, Scope scope, Storm.Runtime.SyntaxNode node)
    {
        var name = arity > 0 ? BuildArityName(stem, arity) : stem;
        if(scope.Lookup(new LookupRequest(name, MemberVisibility.None, null) { ResolveBase = ResolveBase }) is not NotFoundResult
            || FindByArity(name, stem, arity, scope) is not null)
        {
            return null;
        }

        for(var split = stem.LastIndexOf('.'); split > 0; split = stem.LastIndexOf('.', split - 1))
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
            return ResolveNestedPath(receiver, stem[(split + 1)..].Split('.'), typeArgs, scope, node);
        }

        return null;
    }

    private IMistType ResolveNestedPath(IMistType current, IReadOnlyList<string> segments, TypeArgumentListNode? typeArgs, Scope scope, Storm.Runtime.SyntaxNode node)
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
                ReportResolutionFailure(ProgramModelDiagnostics.UnresolvedType, node, null, new NameValue($"{TypeDisplay.Mist(current)}.{name}"));

                return ErrorType.Instance;
            }

            context.ProgramModel.TypeNamings.Record(member, scope, node);
            var substitution = TypeSubstitution.ForPath(current as ConstructedType, found.BaseConstructions, interner);

            var own = generic ? BindPack(member, ResolveTypeArguments(typeArgs!, scope, member), node) : [];
            var enclosing = substitution.EnclosingInstantiation(member.DeclaringType, interner);

            if(generic || enclosing is not null || member is TypeAlias)
            {
                context.ProgramModel.ConstructorConstraintClosures.RecordType(member, own, node, enclosing, scope, isQualifier: i < segments.Count - 1);
            }

            current = member is TypeAlias aliasMember
                ? substitution.Apply(ExpandAlias(aliasMember, generic ? own : null), interner)
                : generic
                    ? interner.GetOrCreateConstructedType(member, own, enclosing)
                    : substitution.Apply(member, interner);
        }

        return current;
    }
}