using System.Collections.Immutable;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Members;

/// <summary>
/// <para>
/// BRACKET GROUPING IS DELIBERATELY NOT PRESERVED. <c>[A, B]</c> and <c>[A][B]</c> apply the same two
/// attributes, so the model records what the author meant, not how they typed it.
/// </para>
/// <para>
/// THE SUFFIX CONVENTION IS A FILTER, NOT A FALLBACK. <c>[Range(0, 100)]</c> must reach
/// <c>RangeAttribute</c> even though <c>Range</c> also resolves, to the slicing struct. Stopping at the
/// first hit binds that struct unseen: C# applies the filter to the emitted name and binds the
/// attribute the author meant, so only the model is wrong and nothing downstream says so.
/// </para>
/// </summary>
internal sealed class AttributeBuilder(BuilderContext context)
{
    private static readonly ITypeReading Reading = TypeReading.Instance;

    private readonly AttributeDeferral deferral = new();

    public Action Defer(Action buildDeclarations)
    {
        var batch = deferral.Open();
        try
        {
            buildDeclarations();
        }
        finally
        {
            deferral.Close(batch);
        }

        return batch.Resolve;
    }

    public void Build(ImmutableArray<AttributeListNode> lists, List<DeclaredAttribute> target, Scope scope)
    {
        if(!lists.IsDefaultOrEmpty)
        {
            deferral.Take(lists, new Declaration(this, target, scope), Reading);
        }
    }

    private DeclaredAttribute Resolve(AttributeNode node, Scope scope, IMistType? verified)
    {
        var metadataScope = new AttributeScope(scope);
        var attributeType = AttributeLookup.Resolve(node, verified, new WrittenType(node, metadataScope, context), Reading);
        var arguments = new AttributeArguments(attributeType, metadataScope, context);
        var targeting = new AttributeTargeting(arguments, BoundFailureView.Provenance, Reading);
        var values = new AttributeValues(metadataScope, context);

        if(node.Arguments?.ArgList is { } written)
        {
            AttributeArgumentBinding.Bind(written, values, targeting);
        }

        return new DeclaredAttribute(
            node, attributeType, values.Positional, values.Named, arguments.Select(targeting, values.Positional, node));
    }

    private static TypeResult? Probe(string name, Scope scope)
    {
        return scope.Lookup(new LookupRequest(name, MemberVisibility.None, LocationNode: null)) as TypeResult;
    }

    private sealed class Declaration(AttributeBuilder builder, List<DeclaredAttribute> target, Scope scope) : IAttributeTarget
    {
        public TypeResult? Probe(string name)
        {
            return AttributeBuilder.Probe(name, scope);
        }

        public void Add(AttributeNode node, IMistType? verified)
        {
            target.Add(builder.Resolve(node, scope, verified));
        }
    }

    private sealed class WrittenType(AttributeNode node, AttributeScope scope, BuilderContext context) : IAttributeTypes
    {
        public IMistType Failed => ErrorType.Instance;

        public TypeResult? Probe(string name)
        {
            return AttributeBuilder.Probe(name, scope);
        }

        public IMistType Unresolved(string name)
        {
            return context.Resolver.ResolveNamedType(name, scope, node.Name);
        }

        public void Record(IMistType definition)
        {
            context.ProgramModel.TypeNamings.Record(definition, scope, node);
        }

        public IMistType Expand(ITypeAlias alias)
        {
            return context.Resolver.ExpandAlias((TypeAlias)alias, node.TypeArgs, scope, node);
        }

        public IMistType Construct(IMistType definition, TypeArgumentListNode arguments)
        {
            return context.ProgramModel.TypeInterner.GetOrCreateConstructedType(
                definition, context.Resolver.ResolveTypeArguments(arguments, scope, definition));
        }

        public bool RefuseOpen(IMistType found)
        {
            return context.Resolver.RefuseOpenAttributeType(found, scope, node.Name);
        }
    }
}