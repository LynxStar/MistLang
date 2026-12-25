using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Binding;

internal readonly record struct EnumerationMembers(Method? GetEnumerator, Method? MoveNext, Property? Current);

/// <summary>
/// The element is read from the ENUMERABLE CONFORMANCE rather than from a conventionally named
/// <c>GetEnumerator</c>, so it is whatever <c>Standard.IEnumerable</c> was closed with and a type that
/// merely has a method of that name is not mistaken for a sequence. An array answers separately, being a
/// construction of <c>Standard.Array</c> rather than a declared conformance.
/// </summary>
internal static class EnumerableElement
{
    public static IMistType? Of(IMistType collection)
    {
        if(Argument(collection, WellKnownTypes.Array) is { } element)
        {
            return element;
        }

        return Search(collection, TypeSubstitution.Empty, depth: 0);
    }

    /// <summary>
    /// Asked by the loop alone. A flags enum can be looped over without being a sequence, and answering for one in
    /// <see cref="Of"/> would hand a lone flag whole to a <c>params</c> array.
    /// </summary>
    public static IMistType? OfLoop(IMistType collection)
    {
        return FlagsOf(collection) is not null ? Ancestry.Unwrap(collection) : Of(collection);
    }

    public static EnumType? FlagsOf(IMistType collection)
    {
        return EnumClosings.Declared(Ancestry.Unwrap(collection)) is { IsFlags: true } flags ? flags : null;
    }

    public static IMistType? FromClr(IMistType collection, BuilderContext context)
    {
        return Of(collection) is { } element && Argument(collection, WellKnownTypes.Array) is null && Declaring(collection) is MemberType { Assembly.Kind: MistAssemblyKind.Ambient }
            ? RunTimeClosings.Lift(element, context.Resolver.LookupWellKnown(WellKnownTypes.Void), context.ProgramModel.TypeInterner)
            : OfLoop(collection);
    }

    public static EnumerationMembers Members(IMistType collection, SyntaxNode node, Scope scope, BuilderContext context)
    {
        if(Declaring(collection) is not { } declaring
            || declaring is ConcreteType { IsIntrinsic: true }
            || Find(declaring, "GetEnumerator") is not MethodGroupResult group
            || Parameterless(group) is not { } getEnumerator)
        {
            return default;
        }

        var interner = context.ProgramModel.TypeInterner;
        var registry = context.ProgramModel.ConstructorConstraintClosures;
        var closing = TypeSubstitution.ForPath(collection as ConstructedType, group.Paths?.GetValueOrDefault(getEnumerator), interner);
        registry.RecordMember(getEnumerator.Scope, closing, node, scope);
        var enumerator = closing.Apply(getEnumerator.ReturnType, interner);

        if(Declaring(enumerator) is not { } enumerating)
        {
            return new EnumerationMembers(getEnumerator, null, null);
        }

        var moving = Find(enumerating, "MoveNext") as MethodGroupResult;
        var moveNext = moving is null ? null : Parameterless(moving);
        if(moveNext is not null)
        {
            var moveClosing = TypeSubstitution.ForPath(enumerator as ConstructedType, moving?.Paths?.GetValueOrDefault(moveNext), interner);
            registry.RecordMember(moveNext.Scope, moveClosing, node, scope);
        }

        var current = Find(enumerating, "Current") as PropertyResult;
        if(current is not null)
        {
            var currentClosing = TypeSubstitution.ForMember(enumerator as ConstructedType, current, interner);
            registry.RecordStorageMember(current, currentClosing, node, scope);
        }

        return new EnumerationMembers(getEnumerator, moveNext, current?.Property);
    }

    private static LookupResult Find(MistType declaring, string name)
    {
        return TypeMemberLookup.Find(declaring, LookupRequest.Member(name, MemberVisibility.InstanceOnly, null));
    }

    private static Method? Parameterless(MethodGroupResult group)
    {
        return group.Methods.FirstOrDefault(method => method.ParametersList.Count == 0 && !method.Modifiers.IsStatic);
    }

    private static MistType? Declaring(IMistType type)
    {
        return type switch
        {
            TypeAlias { AliasedType: { } aliased } => Declaring(aliased),
            RefinedType refined => Declaring(refined.BaseType),
            ConstructedType constructed => Declaring(constructed.Definition),
            MistType declared => declared,
            _ => null,
        };
    }

    /// <summary>
    /// Carries the substitution each conformance step contributes, so a generic sequence closed at its
    /// use site yields the closed element rather than its parameter. Each step's arguments are closed
    /// through the substitution so far, since a projected list reaches <c>IEnumerable</c> only through
    /// <c>IList</c> and <c>ICollection</c>, each naming the previous one's parameter.
    /// </summary>
    private static IMistType? Search(IMistType type, TypeSubstitution substitution, int depth)
    {
        // A conformance graph is acyclic by construction, but a malformed model must not hang the
        // compiler, and no legitimate hierarchy is anywhere near this deep.
        if(depth > 32)
        {
            return null;
        }

        if(Argument(type, WellKnownTypes.IEnumerable) is { } element)
        {
            return substitution.Apply(element, interner: null);
        }

        if(type is ConstructedType constructed)
        {
            var definition = constructed.Definition;
            var closing = constructed.Enclosing is { } enclosing
                ? substitution.ThroughPath([enclosing], interner: null)
                : substitution;

            if(definition is MemberType generic)
            {
                var closed = constructed.TypeArguments
                    .Select(argument => substitution.Apply(argument, interner: null))
                    .ToList();

                closing = closing.Extend(TypeSubstitution.ForParameters(generic.TypeParametersList, closed));
            }

            return Search(definition, closing, depth + 1);
        }

        if(type is not MemberType member)
        {
            return null;
        }

        foreach(var reached in Reached(member, substitution))
        {
            if(Search(reached, substitution, depth + 1) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    private static IEnumerable<IMistType> Reached(MemberType member, TypeSubstitution closing)
    {
        foreach(var abstractBase in member.BaseAbstractTypes.Where(abstractBase => CopyingMembers.Conforms(member, abstractBase, closing)))
        {
            yield return abstractBase;
        }

        if(member is ConcreteType concrete)
        {
            foreach(var conformance in concrete.ConformancesList)
            {
                yield return conformance.AbstractType;
            }

            if(concrete.BaseType is { } baseType)
            {
                yield return baseType;
            }
        }
    }

    /// <summary>
    /// Both well-known sequence types put the element in their first type argument.
    /// </summary>
    private static IMistType? Argument(IMistType type, WellKnownType definition)
    {
        return type is ConstructedType { TypeArguments.Count: > 0 } constructed
            && constructed.Definition.FullyQualifiedName == definition.FullyQualifiedName
                ? constructed.TypeArguments[0]
                : null
                ;
    }
}