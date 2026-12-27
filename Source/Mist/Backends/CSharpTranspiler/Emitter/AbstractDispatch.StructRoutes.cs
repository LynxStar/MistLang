using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class AbstractDispatch
{
    /// <summary>
    /// The private route of a parent abstract's slot that a struct's private copy of a default calls on itself, at the
    /// values the copy was given. A cast to the parent would run the same answer on a boxed copy of the struct.
    /// </summary>
    private static (Routes Routes, ConstructedType Reached)? StructRoute(Method? method, Expression? receiver)
    {
        if(!QualifiedCall.OnSelf(receiver) || !Dispatched(method))
        {
            return null;
        }

        var slot = method!.SourceDeclaration ?? method;
        return routing is { Owner: StructType owner, Closing.Definition: AbstractType copied } routes && !routes.Kept.ContainsKey(slot)
            && SlotReads.Closing(new ConstructedType(copied, copied.TypeParametersList), slot.DeclaringType!) is { } reached
            && RoutesTo(owner, slot, reached) is { } found ? (found, reached) : null;
    }

    private static Routes? RoutesTo(StructType owner, Method slot, ConstructedType reached)
    {
        var spelled = TypeNameEmitter.Emit(reached);
        using var unsubstituted = TypeNameEmitter.Unsubstituted();
        foreach(var (name, definition, closings) in AbstractClosingEmitter.Answered(owner))
        {
            if(name != spelled || !ReferenceEquals(definition, slot.DeclaringType))
            {
                continue;
            }

            var members = Members(owner, definition, closings, ConformanceAnalyzer.Fillers(owner).ToList());
            return members.Exists(each => ReferenceEquals(each.Member, slot) && !each.Uniform)
                && (members.Exists(each => each.NeedsHostedDefault(owner)) || DispatchedFromCopy(owner, members))
                ? new Routes(owner, name, closings[0], KeptByRoute(members, closings[0])) : null;
        }

        return null;
    }

    /// <summary>
    /// The route that answers a default for a struct declaring a member of its name. Only the route runs on the struct
    /// itself, so a call emitted at the struct's own type names it rather than boxing the struct to reach the interface.
    /// </summary>
    public static string? SharedRoute(StructType type, Method slot, IMistType closing)
    {
        var fillers = ConformanceAnalyzer.Fillers(type).ToList();
        return AbstractClosingEmitter.Answered(type, typeRouted: true)
            .Where(each => ReferenceEquals(each.Definition, slot.DeclaringType) && each.Closings.Exists(own => ContextKeys.Same(own, closing)))
            .Where(each => Members(type, each.Definition, each.Closings, fillers).Exists(member => ReferenceEquals(member.Member, slot) && SharesRoute(type, member)))
            .Select(each => RouteName(slot, each.Spelled)).FirstOrDefault();
    }

    private static bool SharesRoute(ConcreteType owner, Answering answering)
    {
        return owner is StructType && answering is { Shadowed: true, AllDefault: true } && !Dispatched(answering.Member)
            && MemberAccessibility.Widest(answering.Member, owner) != Accessibility.Private;
    }

    private static List<Answering> Members(
        ConcreteType concrete, AbstractType definition, List<ConstructedType> closings, List<ConformanceAnalyzer.Filler> fillers)
    {
        var valueRouted = AbstractClosingEmitter.Slots(definition).Count > 0;
        return definition.MethodsList.Where(member => valueRouted ? Dispatched(member) : member is { Modifiers.IsStatic: false, TypeParametersList.Count: 0 })
            .Where(member => valueRouted || !closings.Exists(closing => QualifiedAnswers.Method(EmissionFlow.Graphs.Clones,
                concrete, closing, member, TypeSubstitution.ForReceiver(closing), interner: null) is not null))
            .Select(member => Answering.Of(member, closings.ConvertAll(closing => (closing, ConformanceAnswers.Method(EmissionFlow.Graphs.Clones,
                member, TypeSubstitution.ForReceiver(closing), fillers, valueRouted ? Mapped(concrete, closing, member) : null, interner: null, concrete, valueRouted ? closing : null)?.Member)), concrete, valueRouted))
            .Where(each => each.Answers.TrueForAll(answer => answer.Answer is not null || each.Member.Body is not null)).ToList();
    }

    private static bool DispatchedFromCopy(ConcreteType concrete, List<Answering> members)
    {
        var varying = concrete is StructType ? members.FindAll(each => !each.Uniform).ConvertAll(each => each.Member) : [];
        return varying.Count > 0 && AbstractClosingEmitter.Reached(concrete)
            .Where(definition => !ReferenceEquals(definition, varying[0].DeclaringType) && AbstractClosingEmitter.Slots(definition).Count > 0)
            .SelectMany(definition => definition.MethodsList)
            .Any(copied => copied is { Body: { } body, Modifiers.IsStatic: false } && BodyWalker.DescendantsAndSelf(body)
                .Any(node => SiblingRoute(node) is { } called && varying.Contains(called)));
    }
}