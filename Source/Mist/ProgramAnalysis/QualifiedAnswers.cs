using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

/// <summary>
/// What members qualified by a closing answer (explicit-closing-implementations). Stage 5 asks it which member
/// fills a slot at one closing and whether a call on the type is ambiguous, and the emitter asks it which
/// closing a call on the type goes through, so the three never disagree. A qualified member is found nearest
/// on the receiver's base chain first, as C# finds an explicit implementation. <see cref="Call"/> counts every
/// closing's answer, a `with` mapping's included, and is null where the receiver qualifies no slot of the
/// abstract, which leaves the call to the rules that held before. <see cref="Splits"/> holds where the type reaches
/// the abstract at more than one closing and qualifies a slot of it: no one restated default could then answer
/// every closing, so each closing reaches its default through that closing alone, and a call on the type of it
/// is ambiguous.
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

    public static IReadOnlyList<ClosingAnswer>? Call(IMistType receiver, object? selected, IMistType? selectedClosing = null)
    {
        var start = OptionalUnion.InnerType(receiver) ?? receiver;

        if(SlotOwner(selected) is not { } abstractType || (start is ConstructedType constructed ? constructed.Definition : start) is not ConcreteType || !Engages(start, abstractType))
        {
            return null;
        }

        var answers = new List<ClosingAnswer>();

        var closings = Closings(start, abstractType);
        var chosen = closings.Find(each => selectedClosing is not null && ContextKeys.Same(each.Closing, selectedClosing));
        var signature = chosen.Substitution is { } receiverSubstitution && selected is Method slot
            ? OverloadSignature.Of(slot, receiverSubstitution, interner: null)
            : null;
        foreach(var (closing, substitution, mappings) in closings)
        {
            if((signature is null || signature == OverloadSignature.Of((Method)selected!, substitution, interner: null))
                && Answer(start, closing, selected!, substitution, mappings) is { } answer)
            {
                answers.Add(answer);
            }
        }

        return answers;
    }

    public static ClosingAnswer? At(IMistType receiver, IMistType closing, object selected)
    {
        if(SlotOwner(selected) is not { } abstractType)
        {
            return null;
        }

        foreach(var (each, substitution, mappings) in Closings(receiver, abstractType))
        {
            if(ContextKeys.Same(each, closing))
            {
                return Answer(receiver, each, selected, substitution, mappings);
            }
        }

        return null;
    }

    public static AbstractType? SlotOwner(object? selected)
    {
        return selected switch
        {
            Method { Modifiers.IsStatic: false } method => (method.SourceDeclaration ?? method).DeclaringType as AbstractType,
            Property { Modifiers.IsStatic: false } property => property.DeclaringType as AbstractType,
            _ => null,
        };
    }

    public static bool Splits(ConcreteType type, AbstractType abstractType)
    {
        return Engages(type, abstractType) && Closings(type, abstractType).Count > 1;
    }

    private static bool Engages(IMistType receiver, AbstractType abstractType)
    {
        return ConformanceAnalyzer.ReceiverChain(receiver).Any(link =>
            link.Type.MethodsList.Exists(method => Of(method.ImplementedClosing, abstractType))
            || link.Type.PropertiesList.Exists(property => Of(property.ImplementedClosing, abstractType)));
    }

    private static bool Of(IMistType? closing, AbstractType abstractType)
    {
        return closing is not null and not ErrorType && ReferenceEquals((closing as ConstructedType)?.Definition ?? closing, abstractType);
    }

    private static List<(IMistType Closing, TypeSubstitution Substitution, IEnumerable<MemberMapping> Mappings)> Closings(IMistType receiver, AbstractType abstractType)
    {
        return ReachedByOwner(receiver).Where(each => ReferenceEquals(each.Abstract, abstractType))
            .Select(each => (each.Closing, each.Substitution, each.Owner.ConformancesList.SelectMany(conformance => conformance.Mappings))).ToList();
    }

    internal static IEnumerable<(IMistType Closing, AbstractType Abstract, TypeSubstitution Substitution, ConformanceDeclaration? Conformance)> Reached(IMistType receiver)
    {
        return ReachedByOwner(receiver).Select(each => (each.Closing, each.Abstract, each.Substitution, each.Conformance));
    }

    private static IEnumerable<(ConcreteType Owner, IMistType Closing, AbstractType Abstract, TypeSubstitution Substitution, ConformanceDeclaration? Conformance)> ReachedByOwner(IMistType receiver)
    {
        var seen = new List<IMistType>();

        foreach(var (owner, _, chain) in ConformanceAnalyzer.ReceiverChain(receiver))
        {
            var groups = owner.ConformancesList.Select(conformance => (Roots: (IEnumerable<IMistType>)[conformance.AbstractType], Conformance: (ConformanceDeclaration?)conformance))
                .Prepend((owner.BaseAbstractTypes, null));

            foreach(var (roots, conformance) in groups)
            {
                foreach(var (closing, definition, substitution) in ConformanceAnalyzer.ReachedTypes(roots.Select(root => chain.Apply(root, interner: null)), interner: null, owner, chain))
                {
                    if(!seen.Exists(other => ContextKeys.Same(other, closing)))
                    {
                        seen.Add(closing);
                        yield return (owner, closing, definition, substitution, conformance);
                    }
                }
            }
        }
    }

    private static ClosingAnswer? Answer(IMistType receiver, IMistType closing, object selected, TypeSubstitution substitution, IEnumerable<MemberMapping> mappings)
    {
        if(selected is Property property)
        {
            return Property(receiver, closing, property, substitution, interner: null) is { } filled ? new ClosingAnswer(closing, filled, Qualified: true)
                : Mapped(mappings, closing, property.Name, property, substitution) is { } mappedProperty ? new ClosingAnswer(closing, mappedProperty, Qualified: false) : null;
        }

        var slot = (Method)selected;
        slot = slot.SourceDeclaration ?? slot;

        return Method(receiver, closing, slot, substitution, interner: null) is { } qualified ? new ClosingAnswer(closing, qualified, Qualified: true)
            : Mapped(mappings, closing, slot.Name, slot, substitution) is { } mapped ? new ClosingAnswer(closing, mapped, Qualified: false)
            : slot.Body is not null ? new ClosingAnswer(closing, slot, Qualified: false) : null;
    }

    private static object? Mapped(IEnumerable<MemberMapping> mappings, IMistType closing, string name, object slot, TypeSubstitution substitution)
    {
        foreach(var mapping in mappings)
        {
            if(mapping.TargetName != name || !ContextKeys.Same(mapping.Declarer, closing))
            {
                continue;
            }

            switch(mapping, slot)
            {
                case (MethodMapping method, Method target)
                    when ReferenceEquals(method.Target, target) || SlotSignatures.Answers(target, method.Target, substitution, TypeSubstitution.Empty, interner: null):
                    return method.Source;
                case (PropertyMapping property, Property _):
                    return property.Source;
            }
        }

        return null;
    }

    private static bool Names(IMistType? named, TypeSubstitution chain, IMistType closing, TypeInterner? interner)
    {
        return named is not null and not ErrorType && ContextKeys.Same(chain.Apply(named, interner), closing);
    }

    internal sealed record ClosingAnswer(IMistType Closing, object Member, bool Qualified);
}