using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Flow;

internal sealed record WaitMember(object Declaration, IMistType? Receiver, TypeSubstitution Closing)
{
    public Func<object, object?>? Binding { get; init; }

    public bool IsRelease { get; private init; }

    public static WaitMember Of(Method method, TypeSubstitution? closing = null)
    {
        var substitution = closing ?? TypeSubstitution.Empty;
        var receiver = (IMistType?)substitution.EnclosingInstantiation(method.DeclaringType, null) ?? method.DeclaringType;
        return new WaitMember(method, receiver, substitution);
    }

    public static WaitMember Release(IMistType type)
    {
        return new WaitMember(PurityJudge.DefinitionOf(type), type, TypeSubstitution.ForReceiver(type as ConstructedType)) { IsRelease = true };
    }

    public bool Equals(WaitMember? other)
    {
        var comparer = Defaultability.ClosingComparer;
        return other is not null && ReferenceEquals(Declaration, other.Declaration) && IsRelease == other.IsRelease
            && comparer.Equals(Receiver, other.Receiver) && Closing.Bindings.Count == other.Closing.Bindings.Count
            && Closing.Bindings.All(pair => other.Closing.Bindings.TryGetValue(pair.Key, out var type) && comparer.Equals(pair.Value, type));
    }

    public override int GetHashCode()
    {
        var comparer = Defaultability.ClosingComparer;
        var bindings = 0;
        foreach(var (parameter, type) in Closing.Bindings)
        {
            bindings ^= HashCode.Combine(parameter, comparer.GetHashCode(type));
        }

        return HashCode.Combine(Declaration, IsRelease, Receiver is null ? 0 : comparer.GetHashCode(Receiver), bindings);
    }
}

internal sealed partial class FlowContent
{
    public WaitMember? TargetOf(MemberRun run, WaitMember caller)
    {
        var self = run.Receiver.Kind == ReceiverKind.Self || run.Receiver.Source is ThisExpression;
        var receiver = ReceiverOf(run, caller, self);
        var selected = run.Member;
        var member = self && selected is not null ? caller.Binding?.Invoke(selected) : null;
        member ??= run.Implementation ?? selected;
        if(receiver is not null && PurityJudge.DefinitionOf(receiver) is ConcreteType concrete)
        {
            if(member is Property { DeclaringType: AbstractType contract } slot)
            {
                var fillers = ConformanceAnalyzer.Fillers(receiver).ToList();
                foreach(var reached in QualifiedAnswers.Reached(receiver).Where(item => item.Abstract == contract))
                {
                    if(ConformanceAnswers.Property(slotClones, slot, reached.Substitution, fillers, reached.Conformance, interner,
                        concrete, reached.Closing, receiver)?.Member is { } answer)
                    {
                        member = answer;
                        break;
                    }
                }
            }
            else if(member is Method { DeclaringType: AbstractType } method && run.Implementation is null)
            {
                member = SlotFillers.Answers(slotClones, concrete, SlotFillers.IsDispatched)
                    .FirstOrDefault(pair => pair.Slot == (method.SourceDeclaration ?? method)).Filler ?? method;
            }
        }

        var declaring = member switch
        {
            Method method => method.DeclaringType,
            Property property => property.DeclaringType,
            Indexer indexer => indexer.DeclaringType,
            ConcreteType type => type,
            _ => null,
        };
        var declaration = member switch
        {
            Property property => run.Kind == RunKind.Set ? property.Setter : property.Getter,
            Indexer indexer => run.Kind == RunKind.Set ? indexer.Setter : indexer.Getter,
            Method method => method.SourceDeclaration ?? method.DefaultDeclaration ?? method,
            _ => member,
        };
        if(declaration is null or TypeParameter)
        {
            return null;
        }

        var substitution = run.Closing.CloseArguments(closing, interner);
        if(declaring is not null)
        {
            var inherited = receiver is null ? null : Ancestry.SubstitutionTo(receiver, declaring, interner);
            if(inherited is null && declaring is not AbstractType)
            {
                receiver = substitution.EnclosingInstantiation(declaring, interner) ?? (IMistType)declaring;
            }

            substitution = (inherited ?? TypeSubstitution.ForReceiver(receiver as ConstructedType)).Extend(substitution);
        }
        else if(declaration is Method { DeclaringBlock: null })
        {
            substitution = closing.Extend(substitution);
            receiver = caller.Receiver;
        }

        if(declaration is Method target && run.TypeArguments.Count > 0)
        {
            substitution = substitution.Extend(TypeSubstitution.ForMethod(target, [.. run.TypeArguments.Select(Close)]));
        }

        return new WaitMember(declaration, receiver, substitution);
    }

    private IMistType? ReceiverOf(MemberRun run, WaitMember caller, bool self)
    {
        var receiver = run.Receiver.Source switch
        {
            _ when self => caller.Receiver,
            _ when owners.GetValueOrDefault(run.Site) is Pattern pattern => Close(pattern.NarrowedType),
            _ when run.Site is ListPattern list => Close(list.NarrowedType),
            Expression source => Close(source.Type),
            ForEachStatement { GetEnumerator: { } get } => Close(get.ReturnType),
            _ => null,
        };
        if(run.Kind == RunKind.Delegate && run.Site is Constructor { DeclaringType: ConcreteType { BaseType: { } parent } } chain
            && chain.ChainKind != ConstructorChainKind.This)
        {
            receiver = Close(parent);
        }

        if(receiver is not null)
        {
            receiver = ConversionRelation.Unrefined(OptionalUnion.InnerType(receiver) ?? receiver);
        }

        return receiver;
    }
}