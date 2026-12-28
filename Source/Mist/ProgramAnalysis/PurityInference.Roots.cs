using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

internal sealed partial class PurityInference
{
    private void Seed()
    {
        foreach(var type in seeded.Types.OfType<MemberType>())
        {
            foreach(var property in type.PropertiesList)
            {
                Note(property);
            }

            foreach(var indexer in type.IndexersList)
            {
                Note(indexer);
            }
        }

        foreach(var block in seeded.Extensions)
        {
            foreach(var property in block.PropertiesList)
            {
                Note(property);
            }

            shadowed.UnionWith(block.MethodsList.Where(RunsTheObjectsOwn));
        }

        foreach(var root in seeded.Bodies)
        {
            object? member = root.Member switch
            {
                Method method when ReferenceEquals(method.Body, root.Root) => method,
                Constructor constructor when root.Root is Expression argument && constructor.ChainArgumentsList.Contains(argument) => constructor,
                Property property => AccessorOf(property.Getter, property.Setter, root.Root),
                Indexer indexer => AccessorOf(indexer.Getter, indexer.Setter, root.Root),
                _ => null,
            };

            if(member is Constructor built && ReferenceEquals(built.Body, root.Root))
            {
                RegisterConstructor(built, root.Root);
            }
            else if(member is not null && !(member is Method extension && shadowed.Contains(extension)))
            {
                Register(member, root.Root);
            }
        }

        foreach(var constructor in constructors)
        {
            if(publishedConstructors.Of(constructor) is not null)
            {
                continue;
            }

            if(constructor is Constructor { Body: { } body } method)
            {
                _ = Discover(method, body);
            }
            else if(constructor is ConcreteType type)
            {
                _ = Discover(type);
            }
        }
    }

    /// <summary>
    /// C# prefers Object's own members to these extensions, so their bodies do not run through
    /// instance calls; Requirement 9.1 permits only their declared promises.
    /// </summary>
    private static bool RunsTheObjectsOwn(Method method)
    {
        return !method.Modifiers.IsStatic && (method.Name, method.ParametersList.Count) is ("ToString", 0) or ("GetHashCode", 0) or ("Equals", 1);
    }

    public static IEnumerable<Expression> InstanceInitializers(Constructor constructor)
    {
        if(constructor.Modifiers.IsStatic || constructor.ChainKind == ConstructorChainKind.This || constructor.DeclaringType is not ConcreteType type)
        {
            return [];
        }

        return InstanceInitializers(type);
    }

    public static IEnumerable<Expression> InstanceInitializers(ConcreteType type)
    {
        foreach(var slot in InstanceStorage.Of(type))
        {
            if(slot.Initializer is { } initializer)
            {
                yield return initializer;
            }
        }
    }

    public static IEnumerable<Expression> ImplicitConstructorInitializers(ConcreteType type)
    {
        return Defaultability.IsDefaultable(type) ? [] : InstanceInitializers(type);
    }

    internal static PropertyAccessor? AccessorOf(PropertyAccessor? getter, PropertyAccessor? setter, object root)
    {
        if(getter is not null && (ReferenceEquals(getter.Body, root) || ReferenceEquals(getter.ExpressionBody, root)))
        {
            return getter;
        }

        if(setter is not null && (ReferenceEquals(setter.Body, root) || ReferenceEquals(setter.ExpressionBody, root)))
        {
            return setter;
        }

        return null;
    }

    private void RegisterConstructor(Constructor constructor, object body)
    {
        Register(constructor, body);
        foreach(var argument in constructor.ChainArgumentsList)
        {
            Register(constructor, argument);
        }

        foreach(var initializer in InstanceInitializers(constructor))
        {
            Register(constructor, initializer);
        }
    }

    private void Register(object member, object root)
    {
        if(!roots.TryGetValue(member, out var known))
        {
            known = [];
            roots[member] = known;
        }

        if(known.Contains(root))
        {
            return;
        }

        known.Add(root);
        memberOfRoot[root] = member;
        dirty = true;
        _ = inferred.TryAdd(member, Promise.All);
        Changed(member);
        Changed(root);
        Collect(root, root);
    }

    private object? OriginsMember(object? member)
    {
        return member is PropertyAccessor accessor && OwnerOf(accessor) is { } owner
            ? (object?)owner.Property ?? owner.Indexer
            : member;
    }

    private void Collect(object node, object scope)
    {
        NoteAccessed(node);

        foreach(var child in BodyWalker.ChildrenOf(node))
        {
            switch(child)
            {
                case LambdaExpression lambda:
                    Enclose(lambda, lambda, scope);
                    Collect(lambda, lambda);
                    break;

                case LocalFunctionStatement function:
                    Enclose(function.Function, function, scope);
                    Collect(function, function);
                    break;

                default:
                    Collect(child, scope);
                    break;
            }
        }
    }

    private void Enclose(object member, object closure, object scope)
    {
        if(enclosingOf.TryGetValue(closure, out var known) && ReferenceEquals(known, scope))
        {
            return;
        }

        enclosingOf[closure] = scope;
        closureOf[member] = closure;
        _ = inferred.TryAdd(member, Promise.All);
        Changed(member);
        Changed(closure);
    }

    private void NoteAccessed(object node)
    {
        switch(node)
        {
            case NewExpression allocation when ConstructionCalls.ConstructorOf(allocation) is { } constructor
                && publishedConstructors.Of(constructor) is null:
                switch(constructor)
                {
                    case Constructor { Body: { } body } method when !inferred.ContainsKey(method.SourceDeclaration ?? method):
                        var declared = method.SourceDeclaration as Constructor ?? method;
                        _ = Discover(declared, declared.Body ?? body);
                        break;

                    case ConcreteType type when !roots.ContainsKey(type):
                        _ = Discover(type);
                        break;
                }

                break;

            case PropertyReferenceExpression reference:
                Note(reference.Property);
                break;

            case MemberAccessExpression { Member: PropertyResult found }:
                Note(found.Property);
                break;

            case ExtensionPropertyAccessExpression extension:
                Note(extension.Property);
                break;

            case ObjectInitializerAssignment { IsTargetFailed: false, Member: PropertyResult found }:
                Note(found.Property);
                break;

            case PropertySubpattern { IsMemberFailed: false, Member: PropertyResult found }:
                Note(found.Property);
                break;

            case IndexExpression index:
                if(index.Indexer is { } indexer)
                {
                    Note(indexer);
                }

                if(index.FromEnd is { } counted)
                {
                    Note(counted.Count);
                }

                Note(index.Slice);
                break;

            case ListPattern list:
                if(list.Reads is { } reads)
                {
                    Note(reads.Count);
                    Note(reads.Indexer);
                }

                Note(list.Slice);
                break;
        }
    }

    private void Note(CountedSlice? slice)
    {
        if(slice is null)
        {
            return;
        }

        Note(slice.Count);

        if(slice.Indexer is { } indexer)
        {
            Note(indexer);
        }
    }

    private void Note(Property property)
    {
        if(property.Getter is { } getter)
        {
            Note(getter, new AccessorOwner(property.Modifiers, property.DeclaringType, IsSetter: false, property, null));
        }

        if(property.Setter is { } setter)
        {
            Note(setter, new AccessorOwner(property.Modifiers, property.DeclaringType, IsSetter: true, property, null));
        }
    }

    private void Note(Indexer indexer)
    {
        if(indexer.Getter is { } getter)
        {
            Note(getter, new AccessorOwner(indexer.Modifiers, indexer.DeclaringType, IsSetter: false, null, indexer));
        }

        if(indexer.Setter is { } setter)
        {
            Note(setter, new AccessorOwner(indexer.Modifiers, indexer.DeclaringType, IsSetter: true, null, indexer));
        }
    }

    private void Note(PropertyAccessor accessor, AccessorOwner owner)
    {
        if(!accessors.TryGetValue(accessor, out var known) || known != owner)
        {
            accessors[accessor] = owner;
            Changed(accessor);
        }
    }
}