using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

/// <summary>
/// What members qualified by a closing answer (explicit-closing-implementations). Stage 5 asks it which member
/// fills a slot at one closing and whether a call on the type is ambiguous, and the emitter asks it which
/// closing a call on the type goes through, so the three never disagree. A qualified member is found nearest
/// on the receiver's base chain first, as C# finds an explicit implementation. <see cref="Call"/> is null
/// where no qualified member answers any closing, which leaves the call to the rules that held before.
/// <see cref="Claims"/> covers a qualified member refused for itself, so its slot is not also reported unfilled.
/// </summary>
internal static class QualifiedAnswers
{
    public static bool IsQualified(Method method)
    {
        return (method.SourceDeclaration ?? method).ImplementedClosing is not null;
    }

    public static Method? Method(IMistType receiver, IMistType closing, Method slot, TypeSubstitution substitution, TypeInterner? interner)
    {
        foreach(var (owner, _, chain) in ConformanceAnalyzer.ReceiverChain(receiver))
        {
            foreach(var member in owner.MethodsList)
            {
                if(member.Name == slot.Name && Names(member.ImplementedClosing, chain, closing, interner)
                    && SlotSignatures.Answers(slot, member, substitution, chain, interner))
                {
                    return member;
                }
            }
        }

        return null;
    }

    public static Property? Property(IMistType receiver, IMistType closing, Property slot, TypeSubstitution substitution, TypeInterner? interner)
    {
        foreach(var (owner, _, chain) in ConformanceAnalyzer.ReceiverChain(receiver))
        {
            foreach(var member in owner.PropertiesList)
            {
                if(member.Name == slot.Name && Names(member.ImplementedClosing, chain, closing, interner) && Implements(slot, member, substitution, chain, interner))
                {
                    return member;
                }
            }
        }

        return null;
    }

    public static bool Implements(Property slot, Property member, TypeSubstitution substitution, TypeSubstitution memberSubstitution, TypeInterner? interner)
    {
        return !slot.Modifiers.IsStatic
            && (member.Getter is null || slot.Getter is not null)
            && (member.Setter is null || slot.Setter is not null)
            && SlotSignatures.Agree(substitution.Apply(slot.Type, interner), memberSubstitution.Apply(member.Type, interner));
    }

    public static bool Claims(ConcreteType receiver, IMistType closing, string name)
    {
        return receiver.MethodsList.Select(method => (method.Name, method.ImplementedClosing))
            .Concat(receiver.PropertiesList.Select(property => (property.Name, property.ImplementedClosing)))
            .Any(member => member.Name == name && member.ImplementedClosing is { } named
                && (named is ErrorType || ConformanceAnalyzer.ReachedTypes([named], interner: null, conformer: null).Any(reached => ContextKeys.Same(reached.Type, closing))));
    }

    public static IReadOnlyList<ClosingAnswer>? Call(IMistType receiver, object? selected)
    {
        var start = OptionalUnion.InnerType(receiver) ?? receiver;
        var (abstractType, isStatic) = selected switch
        {
            Method method => ((method.SourceDeclaration ?? method).DeclaringType as AbstractType, method.Modifiers.IsStatic),
            Property property => (property.DeclaringType as AbstractType, property.Modifiers.IsStatic),
            _ => (null, true),
        };

        if(abstractType is null || isStatic || (start is ConstructedType constructed ? constructed.Definition : start) is not ConcreteType)
        {
            return null;
        }

        var answers = new List<ClosingAnswer>();
        var closings = new List<IMistType>();

        foreach(var (owner, _, chain) in ConformanceAnalyzer.ReceiverChain(start))
        {
            var roots = owner.BaseAbstractTypes.Select(root => chain.Apply(root, interner: null));

            foreach(var (closing, definition, substitution) in ConformanceAnalyzer.ReachedTypes(roots, interner: null, owner, chain))
            {
                if(!ReferenceEquals(definition, abstractType) || closings.Exists(other => ContextKeys.Same(other, closing)))
                {
                    continue;
                }

                closings.Add(closing);

                if(Answer(start, closing, selected!, substitution) is { } answer)
                {
                    answers.Add(answer);
                }
            }
        }

        return answers.Exists(answer => answer.Qualified) ? answers : null;
    }

    private static ClosingAnswer? Answer(IMistType receiver, IMistType closing, object selected, TypeSubstitution substitution)
    {
        if(selected is Property property)
        {
            return Property(receiver, closing, property, substitution, interner: null) is { } filled ? new ClosingAnswer(closing, filled, Qualified: true) : null;
        }

        var slot = (Method)selected;
        slot = slot.SourceDeclaration ?? slot;

        return Method(receiver, closing, slot, substitution, interner: null) is { } qualified
            ? new ClosingAnswer(closing, qualified, Qualified: true)
            : slot.Body is not null ? new ClosingAnswer(closing, slot, Qualified: false) : null;
    }

    private static bool Names(IMistType? named, TypeSubstitution chain, IMistType closing, TypeInterner? interner)
    {
        return named is not null and not ErrorType && ContextKeys.Same(chain.Apply(named, interner), closing);
    }

    internal sealed record ClosingAnswer(IMistType Closing, object Member, bool Qualified);
}