using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.ProgramAnalysis;

/// <summary>
/// Scope follows <see cref="SourceTypes"/>. Owner is null outside type declarations; Member is
/// null for default blocks and enum values. <see cref="SourceRoot.Initializes"/> is the field a
/// default-block entry's value is stored in, found on the bound type for a nested entry.
/// </summary>
internal static class SourceBodies
{
    /// <summary>
    /// Whether the member is trusted to keep what it declares, as a bodiless intrinsic is. A Standard body beside
    /// <c>intrinsic</c> is judged by every ownership and refinement rule, but never for its effect promise.
    /// </summary>
    public static bool IsTrusted(object? member)
    {
        return member is Method { Modifiers.IsIntrinsic: true } or Property { Modifiers.IsIntrinsic: true } or Indexer { Modifiers.IsIntrinsic: true };
    }

    public static IEnumerable<SourceRoot> Of(ProgramModelClass model)
    {
        foreach(var (assembly, unit) in SourceTypes.UnitsOf(model))
        {
            if(unit.TopLevelMethod?.Body is { } topLevel)
            {
                yield return new SourceRoot(topLevel, unit.TopLevelMethod.DeclaringType, assembly, unit.TopLevelMethod);
            }

            foreach(var type in unit.Types.SelectMany(AndNested))
            {
                foreach(var (root, member) in OfType(type))
                {
                    yield return new SourceRoot(root, type, assembly, member);
                }

                foreach(var (value, stored, storedType, path) in OfDefaults((type as ConcreteType)?.DefaultBlock?.Entries ?? [], type, [], model.TypeInterner))
                {
                    yield return new SourceRoot(value, type, assembly, Member: null) { Initializes = stored, StoredType = storedType, DefaultOverridePath = path };
                }
            }

            foreach(var block in unit.Extensions)
            {
                foreach(var (root, member) in OfExtension(block))
                {
                    yield return new SourceRoot(root, Owner: null, assembly, member);
                }
            }
        }
    }

    private static IEnumerable<MistType> AndNested(MistType type)
    {
        yield return type;

        foreach(var nested in type.NestedTypes.SelectMany(AndNested))
        {
            yield return nested;
        }
    }

    private static IEnumerable<(object Root, object? Member)> OfType(MistType type)
    {
        if(type is MemberType member)
        {
            foreach(var root in OfMembers(member))
            {
                yield return root;
            }
        }
        else if(type is EnumType enumType)
        {
            foreach(var enumMember in enumType.MembersList)
            {
                if(enumMember.Value is { } value)
                {
                    yield return (value, null);
                }
            }
        }
    }

    internal static IEnumerable<(object Root, object? Member)> OfMembers(MemberType member)
    {
        foreach(var method in member.EnumerateDelegates())
        {
            if(method.Body is { } body)
            {
                yield return (body, method);
            }

            if(method is Constructor constructor)
            {
                foreach(var argument in constructor.ChainArgumentsList)
                {
                    yield return (argument, constructor);
                }
            }
        }

        foreach(var property in member.PropertiesList)
        {
            if(property.Initializer is { } initializer)
            {
                yield return (initializer, property);
            }

            foreach(var root in OfAccessors(property.Getter, property.Setter))
            {
                yield return (root, property);
            }
        }

        foreach(var indexer in member.IndexersList)
        {
            foreach(var root in OfAccessors(indexer.Getter, indexer.Setter))
            {
                yield return (root, indexer);
            }
        }

        if(member is not ConcreteType concrete)
        {
            yield break;
        }

        foreach(var field in concrete.FieldsList)
        {
            if(field.Initializer is { } initializer)
            {
                yield return (initializer, field);
            }
        }
    }

    internal static IEnumerable<(object Root, object? Member)> OfExtension(ExtensionBlock block)
    {
        foreach(var method in block.MethodsList)
        {
            if(method.Body is { } body)
            {
                yield return (body, method);
            }
        }

        foreach(var property in block.PropertiesList)
        {
            foreach(var root in OfAccessors(property.Getter, property.Setter))
            {
                yield return (root, property);
            }
        }
    }

    private static IEnumerable<object> OfAccessors(params PropertyAccessor?[] accessors)
    {
        foreach(var accessor in accessors)
        {
            if(accessor?.Body is { } body)
            {
                yield return body;
            }

            if(accessor?.ExpressionBody is { } expressionBody)
            {
                yield return expressionBody;
            }
        }
    }

    private static IEnumerable<(Expression Value, Field? Stored, IMistType? StoredType, string[] Path)> OfDefaults(
        IReadOnlyList<DefaultEntry> entries, IMistType? holder, IReadOnlyList<string> path, TypeInterner interner)
    {
        var closed = holder as ConstructedType;
        var declaring = (closed?.Definition ?? holder) as ConcreteType;
        var closing = TypeSubstitution.ForReceiver(closed);

        foreach(var entry in entries)
        {
            switch(entry)
            {
                case DefaultValueEntry valued:
                    var field = declaring?.FieldsList.Find(field => field.Name == valued.FieldName);
                    yield return (valued.Value, field, field is null ? null : closing.Apply(field.Type, interner), [.. path, valued.FieldName]);
                    break;

                case DefaultBindingEntry binding:
                    foreach(var root in OfDefaults(binding.NestedEntries, binding.BoundType, [.. path, binding.FieldName], interner))
                    {
                        yield return root;
                    }

                    break;
            }
        }
    }
}

internal sealed record SourceRoot(object Root, MistType? Owner, MistAssembly Assembly, object? Member)
{
    public Scope? Scope => (Member switch
    {
        Method method => method.Scope,
        Property property => property.Scope,
        Indexer indexer => indexer.Scope,
        Field stored => stored.Scope,
        _ => null,
    }) ?? Owner?.Scope;

    public IEnumerable<(object Node, Scope? Scope)> ScopedNodes()
    {
        return BodyWalker.DescendantsAndSelf(Root, Scope, static (node, enclosing) =>
            node is LocalFunctionStatement local ? local.Function.Scope : enclosing);
    }

    public Field? Initializes { get; init; }
    public IMistType? StoredType { get => field ?? Initializes?.Type; init; }
    public IReadOnlyList<string>? DefaultOverridePath { get; init; }
}