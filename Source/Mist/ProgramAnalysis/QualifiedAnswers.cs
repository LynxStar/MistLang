using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

/// <summary>
/// What members qualified by a closing answer (explicit-closing-implementations). Stage 5 and the emitter both ask
/// here, so slot filling, ambiguity and the closing a call goes through never disagree. A qualified member is found
/// nearest on the receiver's base chain first, as C# finds an explicit implementation. <see cref="Call"/> counts every
/// closing's answer, a `with` mapping's included, and is null where the receiver qualifies no slot of the abstract,
/// which leaves the call to the rules for unqualified members. <see cref="Splits"/> holds where the type reaches the
/// abstract at more than one closing and qualifies a slot of it: no one restated default could answer every closing, so
/// each closing reaches its default through that closing alone, and a call to the default on the type is ambiguous.
/// <see cref="Claims"/> covers a qualified member refused for itself, so its slot is not also reported unfilled.
/// </summary>
internal static class QualifiedAnswers
{
    public static bool IsQualified(Method method)
    {
        return (method.SourceDeclaration ?? method).ImplementedClosing is not null;
    }

    public static Method? Method(CloneDerivation clones, IMistType receiver, IMistType closing, Method slot, TypeSubstitution substitution, TypeInterner? interner, ConcreteType? writer = null)
    {
        foreach(var (owner, chain) in Qualifying(clones, receiver, closing, slot, substitution, interner, writer))
        {
            foreach(var member in owner.MethodsList)
            {
                if(member.Name == slot.Name && Names(member.ImplementedClosing, chain, closing, interner)
                    && SlotSignatures.Answers(clones, slot, member, substitution, chain, interner))
                {
                    return member;
                }
            }
        }

        return null;
    }

    public static Property? Property(CloneDerivation clones, IMistType receiver, IMistType closing, Property slot, TypeSubstitution substitution, TypeInterner? interner, ConcreteType? writer = null)
    {
        foreach(var (owner, chain) in Qualifying(clones, receiver, closing, slot, substitution, interner, writer))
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

    /// <summary>
    /// Where a type lists the closing again, the nearest type from it up that fills the slot answers ahead of a farther
    /// ancestor's qualified or mapped member, as in C#. Where none before that ancestor fills it, its answer is kept
    /// (explicit-closing-implementations 5.4 and 8.3). A body an ancestor wrote (<paramref name="writer"/>) keeps the
    /// answer it has there, so no member of a struct nearer than its writer answers it: struct inheritance overrides
    /// nothing.
    /// </summary>
    public static IEnumerable<(ConcreteType Type, TypeSubstitution Chain)> Qualifying(CloneDerivation clones,
        IMistType receiver, IMistType closing, object slot, TypeSubstitution substitution, TypeInterner? interner, ConcreteType? writer)
    {
        var links = ConformanceAnalyzer.ReceiverChain(receiver).ToList();
        var written = !links.Exists(link => ReferenceEquals(link.Type, writer));
        var listed = false;
        foreach(var (index, (type, _, chain)) in links.Index())
        {
            written = written || ReferenceEquals(type, writer);
            if(written)
            {
                yield return (type, chain);
            }

            listed = listed || (written && type.BaseType is not null && Lists(type, chain, closing));
            var inherited = links.Skip(index + 1).Select(link => (link.Type, link.Substitution));
            if(listed && Fills(clones, type, chain, closing, slot, substitution, interner, inherited))
            {
                yield break;
            }
        }
    }

    public static bool Lists(ConcreteType type, TypeSubstitution chain, IMistType closing)
    {
        return AbstractInheritance.Reached(TypeSlots.Reached(type).Select(root => chain.Apply(root, interner: null)), interner: null)
            .Any(reached => ContextKeys.Same(reached.Type, closing));
    }

    private static bool Fills(CloneDerivation clones,
        ConcreteType type, TypeSubstitution chain, IMistType closing, object slot, TypeSubstitution substitution, TypeInterner? interner,
        IEnumerable<(ConcreteType Type, TypeSubstitution Chain)> inherited)
    {
        var name = slot is Method named ? named.Name : ((Property)slot).Name;
        return Mapped(clones, type.ConformancesList.SelectMany(conformance => conformance.Mappings), closing, name, slot, substitution) is not null || (slot is Method method
            ? type.MethodsList.Exists(own => own is { ImplementedClosing: null, Modifiers: { IsStatic: false, Accessibility: Accessibility.Public } }
                && own.Name == name && SlotSignatures.Answers(clones, method, own, substitution, chain, interner)
                && !ConformanceAnswers.LeavesToInherited(clones, method, own, substitution, chain, inherited, interner))
            : type.PropertiesList.Exists(own => own is { ImplementedClosing: null, Modifiers: { IsStatic: false, Accessibility: Accessibility.Public } }
                && own.Name == name && SlotSignatures.Agree(substitution.Apply(((Property)slot).Type, interner), chain.Apply(own.Type, interner))));
    }

    public static bool IsAnswer(CloneDerivation clones, MemberType receiver, IMistType closing, object member)
    {
        return receiver is not StructType { BaseType: not null } derived || Reached(derived).Where(each => ContextKeys.Same(each.Closing, closing))
            .Any(each => member is Method
                ? each.Abstract.MethodsList.Exists(slot => ReferenceEquals(Method(clones, derived, closing, slot, each.Substitution, interner: null), member))
                : each.Abstract.PropertiesList.Exists(slot => ReferenceEquals(Property(clones, derived, closing, slot, each.Substitution, interner: null), member)));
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

    public static IReadOnlyList<ClosingAnswer>? Call(CloneDerivation clones,
        IMistType receiver, object? selected, IMistType? selectedClosing = null, ConcreteType? writer = null, Func<Method, TypeSubstitution, bool>? admits = null)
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
        foreach(var (closing, substitution) in closings)
        {
            if((signature is null || signature == OverloadSignature.Of((Method)selected!, substitution, interner: null))
                && (admits is null || selected is not Method called || admits(called, substitution))
                && Answer(clones, start, closing, selected!, substitution, writer) is { } answer)
            {
                answers.Add(answer);
            }
        }

        return answers;
    }

    public static ClosingAnswer? At(CloneDerivation clones, IMistType receiver, IMistType closing, object selected, ConcreteType? writer = null)
    {
        if(SlotOwner(selected) is not { } abstractType)
        {
            return null;
        }

        foreach(var (each, substitution) in Closings(receiver, abstractType))
        {
            if(ContextKeys.Same(each, closing))
            {
                return Answer(clones, receiver, each, selected, substitution, writer);
            }
        }

        return null;
    }

    public static bool YieldsToPlainMember(CloneDerivation clones, ConcreteType type, IMistType closing, object selected)
    {
        return At(clones, type, closing, selected) is null;
    }

    public static bool AnsweredByWith(ConcreteType type, IMistType closing)
    {
        return type is StructType { BaseType: not null }
            && Reached(type).Any(each => each.Conformance is not null && ContextKeys.Same(each.Closing, closing));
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

    private static List<(IMistType Closing, TypeSubstitution Substitution)> Closings(IMistType receiver, AbstractType abstractType)
    {
        return ReachedByOwner(receiver).Where(each => ReferenceEquals(each.Abstract, abstractType))
            .Select(each => (each.Closing, each.Substitution)).ToList();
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

    private static ClosingAnswer? Answer(CloneDerivation clones,
        IMistType receiver, IMistType closing, object selected, TypeSubstitution substitution, ConcreteType? writer)
    {
        if(selected is Property property)
        {
            return Property(clones, receiver, closing, property, substitution, interner: null, writer) is { } filled ? new ClosingAnswer(closing, filled, Qualified: true)
                : Mapped(clones, receiver, closing, property.Name, property, substitution, writer);
        }

        var slot = (Method)selected;
        slot = slot.SourceDeclaration ?? slot;

        return Method(clones, receiver, closing, slot, substitution, interner: null, writer) is { } qualified ? new ClosingAnswer(closing, qualified, Qualified: true)
            : Mapped(clones, receiver, closing, slot.Name, slot, substitution, writer)
                ?? (slot.Body is not null ? new ClosingAnswer(closing, slot, Qualified: false) : null);
    }

    private static ClosingAnswer? Mapped(CloneDerivation clones,
        IMistType receiver, IMistType closing, string name, object slot, TypeSubstitution substitution, ConcreteType? writer)
    {
        return Qualifying(clones, receiver, closing, slot, substitution, interner: null, writer)
            .Select(link => Mapped(clones, link.Type.ConformancesList.SelectMany(conformance => conformance.Mappings), closing, name, slot, substitution))
            .FirstOrDefault(answer => answer is not null);
    }

    private static ClosingAnswer? Mapped(CloneDerivation clones, IEnumerable<MemberMapping> mappings, IMistType closing, string name, object slot, TypeSubstitution substitution)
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
                    when ReferenceEquals(method.Target, target) || SlotSignatures.Answers(clones, target, method.Target, substitution, TypeSubstitution.Empty, interner: null):
                    return new ClosingAnswer(closing, method.Source, Qualified: false, method);
                case (PropertyMapping property, Property _):
                    return new ClosingAnswer(closing, property.Source, Qualified: false, property);
            }
        }

        return null;
    }

    private static bool Names(IMistType? named, TypeSubstitution chain, IMistType closing, TypeInterner? interner)
    {
        return named is not null and not ErrorType && ContextKeys.Same(chain.Apply(named, interner), closing);
    }

    internal sealed record ClosingAnswer(IMistType Closing, object Member, bool Qualified, MemberMapping? Mapping = null);
}