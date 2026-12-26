using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

/// <summary>
/// Phase 3, which produces the resolved AST-free bound tree.
/// <para>
/// Three walks rather than one, because <see cref="MemberType.EnumerateDelegates"/> reaches only
/// what is shaped like a method. An initializer is an expression rather than a body, and an
/// accessor is not a <see cref="Method"/> at all, so each needs finding separately.
/// </para>
/// <para>
/// Order is irrelevant, within a type and across them, with one exception. Phase 2 resolved every
/// signature already, so no body, chain, initializer or accessor depends on which member was bound
/// first -- but an enum's base may be inferred from its variants' values, and a body converting to or
/// from that enum reads the base, so <see cref="BindEnums"/> runs before everything else.
/// </para>
/// </summary>
internal static class MemberBinder
{
    /// <summary>
    /// Safe to run over any source program even where the binder is unfinished: a construct it does
    /// not yet handle binds to a sentinel node rather than throwing or reporting.
    /// </summary>
    public static void BindAll(IEnumerable<IMistType> sourceTypes, BuilderContext context)
    {
        var pending = new List<Method>();
        foreach(var memberType in sourceTypes.OfType<MemberType>())
        {
            BindDelegates(memberType, context, pending);
            BindInitializers(memberType, context);
            BindAccessors(memberType, context);
        }

        foreach(var method in pending)
        {
            TupleReadBinding.Bind(method, context);
            context.StorageWrites.MarkComplete(method);
        }
    }

    public static void BindEnums(IEnumerable<IMistType> sourceTypes, BuilderContext context)
    {
        foreach(var enumType in sourceTypes.OfType<EnumType>())
        {
            EnumMemberBinder.BindAll(enumType, context);
        }
    }

    /// <summary>
    /// Extension block bodies, which the walks above structurally cannot reach: they range over
    /// TYPES, and a block is not one.
    /// <para>
    /// Source blocks only. An ambient block is projected from assembly metadata and has no body to
    /// bind, which is exactly what a null declaration node means.
    /// </para>
    /// </summary>
    public static void BindExtensions(IEnumerable<ExtensionBlock> blocks, BuilderContext context)
    {
        foreach(var block in blocks)
        {
            if(block.DeclarationNode is null)
            {
                continue;
            }

            foreach(var method in block.MethodsList)
            {
                if(method.Body is not null)
                {
                    BodyBinder.BindDelegate(method, context);
                }

                context.StorageWrites.MarkComplete(method);
            }

            foreach(var property in block.PropertiesList)
            {
                BodyBinder.BindAccessors(
                    property.Getter, property.Setter, new(property.Type, property.TypeIsFailed), [],
                    property.Modifiers.IsStatic, property, property.Scope ?? block.Scope, context);
                context.StorageWrites.MarkComplete(property);
            }
        }
    }

    private static void BindDelegates(MemberType memberType, BuilderContext context, List<Method> pending)
    {
        foreach(var boundDelegate in memberType.EnumerateDelegates())
        {
            // Abstract members and intrinsics legitimately have no body to bind.
            if(boundDelegate is { Body: not null } and not CastOperator { ClonesThrough: not null })
            {
                if(boundDelegate is not Constructor { ChainNode: not null }
                    && (memberType.TypeParametersList.Exists(TupleReadBinding.Open) || boundDelegate.TypeParametersList.Exists(TupleReadBinding.Open))
                    && TupleReadBinding.NeedsClosing(boundDelegate.Body.Node))
                {
                    pending.Add(boundDelegate);
                    continue;
                }

                BodyBinder.BindDelegate(boundDelegate, context);
            }

            context.StorageWrites.MarkComplete(boundDelegate);
        }
    }

    private static void BindInitializers(MemberType memberType, BuilderContext context)
    {
        var concreteType = memberType as ConcreteType;
        if(concreteType is not null)
        {
            foreach(var field in concreteType.FieldsList)
            {
                var scope = field.Modifiers.IsStatic ? concreteType.StaticInitializers : concreteType.InstanceInitializers;
                field.Initializer = AtSlot(
                    OwnedProvenance.IsOwned(field), BodyBinder.BindInitializer(field.Initializer, field.Type, scope, context, field.TypeIsFailed), context);
                context.StorageWrites.MarkComplete(field);
            }

            BindDefaultBlock(concreteType, context);
        }

        foreach(var property in memberType.PropertiesList)
        {
            var initializers = property.Modifiers.IsStatic ? concreteType?.StaticInitializers : concreteType?.InstanceInitializers;
            var scope = initializers ?? property.Scope ?? memberType.Scope;
            property.Initializer = AtSlot(
                OwnedProvenance.IsOwned(property), BodyBinder.BindInitializer(property.Initializer, property.Type, scope, context, property.TypeIsFailed), context);
        }
    }

    private static Expression? AtSlot(bool owned, Expression? bound, BuilderContext context)
    {
        return bound is null ? null : OwnedProvenance.At(context.ProgramModel.Clones, owned ? OwnershipKind.Owned : OwnershipKind.Unrestricted, bound);
    }

    /// <summary>
    /// An entry naming no declared field is left unbound rather than reported: whether a default
    /// block may name something the type does not declare is a rule about a finished model, and
    /// nothing here refuses one.
    /// </summary>
    private static void BindDefaultBlock(ConcreteType concreteType, BuilderContext context)
    {
        foreach(var (entry, field, type) in DefaultValues(concreteType, context.ProgramModel.TypeInterner))
        {
            entry.Value = AtSlot(
                OwnedProvenance.IsOwned(field), BodyBinder.BindInitializer(entry.Value, type, concreteType.DefaultInitializers, context, field.TypeIsFailed), context)!;
            context.StorageWrites.MarkComplete(entry);
        }
    }

    /// <summary>
    /// The field is looked up on the type that DECLARES it -- the bound type for a nested override --
    /// while the scope stays the enclosing type's, which is where the expression was written.
    /// </summary>
    internal static IEnumerable<(DefaultValueEntry Entry, Field Field, IMistType Type)> DefaultValues(ConcreteType concreteType, TypeInterner interner)
    {
        foreach(var entry in concreteType.DefaultBlock?.Entries ?? [])
        {
            var (declaring, closed, values) = entry switch
            {
                DefaultValueEntry value => (concreteType, null, [value]),
                DefaultBindingEntry { BoundType: ConcreteType bound } binding => (bound, null, binding.NestedEntries.OfType<DefaultValueEntry>()),
                DefaultBindingEntry { BoundType: ConstructedType { Definition: ConcreteType bound } constructed } binding
                    => (bound, constructed, binding.NestedEntries.OfType<DefaultValueEntry>()),
                _ => (concreteType, null, Enumerable.Empty<DefaultValueEntry>()),
            };

            var closing = TypeSubstitution.ForReceiver(closed);

            foreach(var value in values)
            {
                if(declaring.FieldsList.Find(field => field.Name == value.FieldName) is { } field)
                {
                    yield return (value, field, closing.Apply(field.Type, interner));
                }
            }
        }
    }

    private static void BindAccessors(MemberType memberType, BuilderContext context)
    {
        foreach(var property in memberType.PropertiesList)
        {
            BodyBinder.BindAccessors(
                property.Getter, property.Setter, new(property.Type, property.TypeIsFailed), [],
                property.Modifiers.IsStatic, property, property.Scope ?? memberType.Scope, context);
            context.StorageWrites.MarkComplete(property);
        }

        foreach(var indexer in memberType.IndexersList)
        {
            BodyBinder.BindAccessors(
                indexer.Getter, indexer.Setter, new(indexer.Type, indexer.TypeIsFailed), indexer.ParametersList,
                indexer.Modifiers.IsStatic, owningProperty: null, indexer.Scope ?? memberType.Scope, context);
            context.StorageWrites.MarkComplete(indexer);
        }
    }
}