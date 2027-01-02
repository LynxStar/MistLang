using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal interface ISequenceClosing
{
    IMistType Apply(IMistType written);

    ISequenceClosing Within(IConstructedType enclosing);

    ISequenceClosing Bind(IMemberType definition, IReadOnlyList<IMistType> arguments);

    bool Conforms(IMemberType declaration, IMistType listed);
}

internal interface ISequenceFacts
{
    IMistType Unwrap(IMistType subject);

    IEnumType? DeclaredEnum(IMistType subject);

    IReadOnlyList<IConformanceDeclaration> ConformancesOf(IConcreteType subject);
}

internal interface ISequenceLifting
{
    IMistType Lift(IMistType element);
}

internal static class SequenceElements
{
    private const string ArrayName = "Standard.Array<,>";
    private const string SequenceName = "Standard.IEnumerable<>";

    public static IMistType? Of(IMistType collection, ISequenceClosing unclosed, ISequenceFacts facts)
    {
        if(Argument(collection, ArrayName) is IMistType element)
        {
            return element;
        }

        return Search(collection, unclosed, 0, facts);
    }

    public static IEnumType? FlagsOf(IMistType collection, ISequenceFacts facts)
    {
        if(facts.DeclaredEnum(facts.Unwrap(collection)) is IEnumType declared && declared.IsFlags)
        {
            return declared;
        }

        return null;
    }

    public static IMistType? OfLoop(IMistType collection, ISequenceClosing unclosed, ISequenceFacts facts)
    {
        if(FlagsOf(collection, facts) is not null)
        {
            return facts.Unwrap(collection);
        }

        return Of(collection, unclosed, facts);
    }

    public static IMistType? Bound(IMistType collection, ISequenceClosing unclosed, ISequenceFacts facts, ISequenceLifting lifting)
    {
        if(Argument(collection, ArrayName) is IMistType item)
        {
            return item;
        }

        if(Search(collection, unclosed, 0, facts) is IMistType element)
        {
            if(Declaring(collection) is IMemberType owner && (int)owner.Assembly.Kind == (int)MistAssemblyKind.Ambient)
            {
                return lifting.Lift(element);
            }

            return element;
        }

        if(FlagsOf(collection, facts) is not null)
        {
            return facts.Unwrap(collection);
        }

        return null;
    }

    public static IMistType Declaring(IMistType subject)
    {
        if(subject is ITypeAlias alias && alias.AliasedType is IMistType aliased)
        {
            return Declaring(aliased);
        }

        if(subject is IRefinedType refined)
        {
            return Declaring(refined.BaseType);
        }

        if(subject is IConstructedType constructed)
        {
            return Declaring(constructed.Definition);
        }

        return subject;
    }

    // A malformed model can hold a cycle, and no real hierarchy comes near this depth.
    private static IMistType? Search(IMistType subject, ISequenceClosing closing, int depth, ISequenceFacts facts)
    {
        if(depth > 32)
        {
            return null;
        }

        if(Argument(subject, SequenceName) is IMistType element)
        {
            return closing.Apply(element);
        }

        if(subject is IConstructedType constructed)
        {
            return Search(constructed.Definition, Entered(constructed, closing), depth + 1, facts);
        }

        if(subject is IMemberType member)
        {
            return Reached(member, closing, depth + 1, facts);
        }

        return null;
    }

    private static ISequenceClosing Entered(IConstructedType constructed, ISequenceClosing closing)
    {
        var entered = closing;
        if(constructed.Enclosing is IConstructedType enclosing)
        {
            entered = closing.Within(enclosing);
        }

        if(constructed.Definition is IMemberType definition)
        {
            var arguments = new List<IMistType>(constructed.TypeArguments.Count);
            foreach(var argument in constructed.TypeArguments)
            {
                arguments.Add(closing.Apply(argument));
            }

            entered = entered.Bind(definition, arguments);
        }

        return entered;
    }

    private static IMistType? Reached(IMemberType member, ISequenceClosing closing, int depth, ISequenceFacts facts)
    {
        foreach(var listed in member.BaseAbstractTypes)
        {
            if(closing.Conforms(member, listed) && Search(listed, closing, depth, facts) is IMistType found)
            {
                return found;
            }
        }

        if(member is IConcreteType concrete)
        {
            foreach(var conformance in facts.ConformancesOf(concrete))
            {
                if(Search(conformance.AbstractType, closing, depth, facts) is IMistType found)
                {
                    return found;
                }
            }

            if(concrete.BaseType is IMistType inherited)
            {
                return Search(inherited, closing, depth, facts);
            }
        }

        return null;
    }

    private static IMistType? Argument(IMistType subject, string definition)
    {
        if(subject is IConstructedType constructed && constructed.Definition.FullyQualifiedName == definition)
        {
            var arguments = constructed.TypeArguments;
            if(arguments.Count > 0)
            {
                return arguments[0];
            }
        }

        return null;
    }
}