using System.Collections.Immutable;
using Mist.Common.Diagnostics;
using Mist.Common.Source;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Resolution;

internal sealed partial class ScopeResolver
{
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
        return NamedTypeLookup.Resolve(name, stem, typeArguments, unresolvedName,
            new NamedTypeSite(this, scope, locationNode, missingSlot), TypeReading.Instance);
    }

    public static bool IsDependentValue(TypeResult? found)
    {
        return AttributeLookup.IsDependentValue(found, TypeReading.Instance);
    }

    internal static bool NonconstantAttributeSlot(TypeResult found, Scope scope)
    {
        return OpenAttribute.Slot(found, new AttributeSite(scope), TypeReading.Instance);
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
        return ReportOpenAttribute(OpenAttribute.InType(type, new AttributeSite(scope), TypeReading.Instance), node);
    }

    public bool RefuseOpenAttributeProjection(
        LookupResult found, TypeSubstitution substitution, Scope scope, Storm.Runtime.SyntaxNode node)
    {
        var site = new AttributeSite(scope, substitution, Interner);
        return ReportOpenAttribute(OpenAttribute.Projection(found, site, TypeReading.Instance), node);
    }

    private bool ReportOpenAttribute(ITypeParameter? slot, Storm.Runtime.SyntaxNode node)
    {
        if(slot is null)
        {
            return false;
        }

        ReportResolutionFailure(ProgramModelDiagnostics.DependentValueInAttribute, node, null, new NameValue(slot.Name));
        return true;
    }

    private sealed class AttributeSite(Scope scope, TypeSubstitution? substitution = null, TypeInterner? interner = null) : IAttributeSite
    {
        public bool InAttribute => AttributeScope.Contains(scope);

        public bool Lifted(IMistType type)
        {
            return type is LiftedType;
        }

        public bool Error(IMistType type)
        {
            return type is ErrorType;
        }

        public IEnumerable<ITypeParameter> Occurrences(IMistType type)
        {
            return TypeParameterOccurrences.In(type);
        }

        public ITypeParameter? Projected(PropertyResult property)
        {
            return property.Property.ProjectedParameter;
        }

        public IMistType Apply(ITypeParameter parameter)
        {
            return substitution!.Apply(parameter, interner!);
        }
    }

    private sealed class NamedTypeSite(ScopeResolver resolver, Scope scope, Storm.Runtime.SyntaxNode node,
        (TypeParameter Receiver, string Slot)? missingSlot) : INamedTypeSite
    {
        private ImmutableArray<SlotValue>.Builder? snapshots;

        public IMistType Unknown => UnknownType.Instance;

        public IMistType Error => ErrorType.Instance;

        public bool HasMissingSlot => missingSlot.HasValue;

        public bool Probing => resolver.context.ProgramModel.Records.IsProbing(typeof(ScopeResolver));

        public LookupResult Lookup(string name)
        {
            return scope.Lookup(new LookupRequest(name, MemberVisibility.None, node, resolver.context.Diagnostics) { ResolveBase = resolver.ResolveBase });
        }

        public void Fail()
        {
            resolver.MarkResolutionFailure();
        }

        public void Record(IMistType type)
        {
            resolver.context.ProgramModel.TypeNamings.Record(type, scope, node);
        }

        public void Dependent(string name)
        {
            resolver.ReportResolutionFailure(ProgramModelDiagnostics.DependentValueUsedAsType, node, null, new NameValue(name));
        }

        public void MissingSlot()
        {
            var slot = missingSlot!.Value;
            resolver.ReportResolutionFailure(ProgramModelDiagnostics.UnresolvedAssociatedType, node, null,
                new NameValue(slot.Receiver.Name), new NameValue(slot.Slot));
        }

        public string? RootNamespace(string name)
        {
            var result = scope.Lookup(new LookupRequest(name, MemberVisibility.None, null) { ResolveBase = resolver.ResolveBase });
            return (result as NamespaceResult)?.NamespaceName;
        }

        public string? ChildNamespace(string parent, string name)
        {
            return (resolver.LookupQualified(parent, name) as NamespaceResult)?.NamespaceName;
        }

        public void Unresolved(string name, QualifiedIdentifierNode? written, int index)
        {
            var span = written switch
            {
                null => node.Span,
                _ when index == 0 => written.IDENTIFIER.Span,
                _ => written.IDENTIFIERs[index - 1].Span,
            };
            resolver.ReportResolutionFailure(ProgramModelDiagnostics.UnresolvedType, node, span, null, new NameValue(name));
        }

        public void Ambiguous(string name, AmbiguousResult result)
        {
            resolver.ReportResolutionFailure(ProgramModelDiagnostics.AmbiguousIdentifier, node, null, new NameValue(name), MemberResolution.Describe(result));
        }

        public string? Written(TypeArgumentListNode syntax)
        {
            return syntax is { Origin: ParsedOrigin { Source.Contents: var source }, Span.Length: > 0 }
                && syntax.Span.End <= source.Length ? source[syntax.Span.Start..syntax.Span.End] : null;
        }

        public IReadOnlyList<IMistType> Bind(IMistType candidate, TypeArgumentListNode syntax)
        {
            return resolver.BindInheritedTypeDiagnosticArguments(candidate, syntax, scope, node);
        }

        public string Display(IReadOnlyList<IMistType> arguments)
        {
            return string.Join(", ", arguments.Select(TypeDisplay.Mist));
        }

        public void Begin(int count)
        {
            snapshots = ImmutableArray.CreateBuilder<SlotValue>(count);
        }

        public void Snapshot(TypeResult candidate, IReadOnlyList<IMistType>? arguments, string? written)
        {
            snapshots!.Add(resolver.SnapshotInheritedType(candidate, arguments ?? [], written));
        }

        public void Inherited(string name, string separator)
        {
            var sequence = new SequenceValue(SlotKind.Type, snapshots!.MoveToImmutable(), Separator: separator, ItemPrefix: "'", ItemSuffix: "'");
            resolver.ReportResolutionFailure(ProgramModelDiagnostics.AmbiguousInheritedType, node, null, new NameValue(name), sequence);
        }
    }

    private IReadOnlyList<IMistType> BindInheritedTypeDiagnosticArguments(
        IMistType candidate, TypeArgumentListNode syntax, Scope scope, Storm.Runtime.SyntaxNode node)
    {
        return BindingAttempt.Probe(context, trial =>
        {
            var resolver = ReferenceEquals(this, context.Resolver) ? trial.Resolver : new ScopeResolver(trial, this);
            return resolver.BindPack(candidate, resolver.ResolveTypeArguments(syntax, scope, candidate), node);
        }, probeOwner: typeof(ScopeResolver));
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