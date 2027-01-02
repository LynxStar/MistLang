using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Resolution;

internal sealed partial class ScopeResolver
{
    internal IMistType ResolveNestedGeneric(
        QualifiedIdentifierNode outer, TypeArgumentListNode outerArgs, QualifiedIdentifierNode nested,
        TypeArgumentListNode? typeArgs, Scope scope, Storm.Runtime.SyntaxNode node, ObjectCreationNestedNode? continuation = null)
    {
        return NestedQualification.Nested(new NestedSite(this, scope, node), outer, outerArgs, nested, typeArgs, continuation);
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
        return NestedQualification.Receiver(new NestedSite(this, scope, node), outer, outerArgs, nested);
    }

    public IMistType CloseNamed(TypeResult found, Scope scope, string written, Storm.Runtime.SyntaxNode node)
    {
        return NestedQualification.Close(new NestedSite(this, scope, node), found, written);
    }

    private IMistType? TryResolveDottedType(
        string stem, TypeArgumentListNode? typeArgs, int arity, Scope scope, Storm.Runtime.SyntaxNode node)
    {
        var written = node switch
        {
            NamedSingleTypeRefSingleTypeRefNode single => single.Name,
            NamedElementTypeRefElementTypeRefNode element => element.Name,
            BaseTypeRefNode entry => entry.Name,
            GenericTypeLiteralExpressionAttributeExpressionNode literal => literal.Name,
            ObjectCreationExpressionPrimaryNode creation => creation.Type,
            ObjectCreationExpressionNoArgsPrimaryNode creation => creation.Type,
            QualifiedIdentifierNode name => name,
            _ => null,
        };
        return NestedQualification.Dotted(new NestedSite(this, scope, node), stem, typeArgs, arity, false, written);
    }

    private sealed class NestedSite(ScopeResolver resolver, Scope scope, Storm.Runtime.SyntaxNode node) : INestedSite
    {
        public bool Rebound()
        {
            for(var current = scope; current is not null; current = current.Parent)
            {
                if(current is CloneScope or ConstructionScope)
                {
                    return true;
                }
            }

            return false;
        }

        public IMistType? Owner()
        {
            return AccessSite.Of(scope).Owner;
        }

        public IMistType? Declarer(IMistType named)
        {
            return (named as DeclaredType)?.DeclaringType;
        }

        public IConstructedType? Enclosing(IMistType named, string? written)
        {
            return resolver.EnclosingConstruction(named, scope, written);
        }

        public IMistType Construct(IMistType named, IConstructedType enclosing)
        {
            return resolver.Construct(named, [], scope, (ConstructedType)enclosing);
        }

        public IMistType Expand(ITypeAlias alias, IReadOnlyList<IMistType>? arguments, bool qualifier)
        {
            return resolver.ExpandAlias((TypeAlias)alias, arguments, node, scope, qualifier);
        }

        public IMistType ExpandMember(ITypeAlias alias, IReadOnlyList<IMistType> arguments, bool qualifier, IConstructedType? enclosing)
        {
            return resolver.ExpandAlias((TypeAlias)alias, arguments, node, scope, qualifier, (ConstructedType?)enclosing);
        }

        public string Slice(string text, int start, int length)
        {
            return text.Substring(start, length);
        }

        public string ArityName(string stem, int arity)
        {
            return BuildArityName(stem, arity);
        }

        public bool Direct(string name)
        {
            return scope.Lookup(new LookupRequest(name, MemberVisibility.None, null) { ResolveBase = resolver.ResolveBase }) is not NotFoundResult;
        }

        public bool Family(string name, string stem, int arity)
        {
            return resolver.FindByArity(name, stem, arity, scope) is not null;
        }

        public IMistType? Prefix(string name)
        {
            return resolver.TryLookupType(name, scope) as DeclaredType;
        }

        public IMistType Definition(string stem, TypeArgumentListNode args, QualifiedIdentifierNode written)
        {
            return resolver.ResolveGenericDefinition(stem, args, scope, node, unresolvedName: written);
        }

        public TypeResult? Member(IMistType receiver, string name)
        {
            var request = LookupRequest.Member(name, MemberVisibility.None, node) with { ResolveBase = resolver.ResolveBase };
            return TypeMemberLookup.Find(receiver, request) is TypeResult { Type: DeclaredType } found ? found : null;
        }

        public INestedSubstitution Path(IMistType receiver, TypeResult found)
        {
            return new NestedSubstitution(TypeSubstitution.ForPath(receiver as ConstructedType, found.BaseConstructions, resolver.Interner), resolver.Interner);
        }

        public IReadOnlyList<IMistType> Arguments(IMistType definition, TypeArgumentListNode? args)
        {
            return args is null ? [] : resolver.BindPack(definition, resolver.ResolveTypeArguments(args, scope, definition), node);
        }

        public void Name(IMistType named)
        {
            resolver.context.ProgramModel.TypeNamings.Record(named, scope, node);
        }

        public void Record(IMistType named, IReadOnlyList<IMistType> arguments, IConstructedType? enclosing, bool qualifier)
        {
            resolver.context.ProgramModel.ConstructorConstraintClosures.RecordType(named, arguments, node, (ConstructedType?)enclosing, scope, qualifier);
        }

        public IMistType Intern(IMistType definition, IReadOnlyList<IMistType> arguments, IConstructedType? enclosing)
        {
            return resolver.Interner.GetOrCreateConstructedType(definition, arguments, (ConstructedType?)enclosing);
        }

        public IMistType Missing(IMistType receiver, string name, QualifiedIdentifierNode? written, int index)
        {
            var span = written is null ? node.Span : index == 0 ? written.IDENTIFIER.Span : written.IDENTIFIERs[index - 1].Span;
            resolver.ReportResolutionFailure(ProgramModelDiagnostics.UnresolvedType, node, span, null, new NameValue($"{TypeDisplay.Mist(receiver)}.{name}"));
            return ErrorType.Instance;
        }

        public bool Failed(IMistType result)
        {
            return result is ErrorType;
        }
    }

    private sealed class NestedSubstitution(TypeSubstitution substitution, TypeInterner interner) : INestedSubstitution
    {
        public IConstructedType? Enclosing(IMistType member)
        {
            return substitution.EnclosingInstantiation(((DeclaredType)member).DeclaringType, interner);
        }

        public IMistType Apply(IMistType member)
        {
            return substitution.Apply(member, interner);
        }
    }
}