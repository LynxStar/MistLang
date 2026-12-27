using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The ancestor a member is selected on when C# would not consider it: C# drops an ancestor's members as soon as a
/// nearer type declares one that could take the arguments, where Mist weighs them all together. A struct declares every
/// slot itself, so nothing hides one from its own body, while an override counts as the slot it fills, which its own
/// class can hide. A copy of a generic spells a type parameter as its argument, on which C# weighs that type's own members
/// instead of the ones the constraint shows. Whether C# could convert an argument is answered yes where unsure, since it
/// converts a constant, or each arm of a switch, to types Mist does not.
/// </summary>
internal static class HiddenSlot
{
    public static IMistType? Closing(IndexExpression index, IMistType? enclosing)
    {
        if(index is not { Slice: null, FromEnd: null, Indexer: { Modifiers.IsStatic: false, DeclaringType: { } owner } selected }
            || (index.Receiver is ThisExpression && enclosing is StructType))
        {
            return null;
        }

        var receiver = Received(index.Receiver);
        return owner is ClassType
            ? selected.Modifiers.Accessibility == Accessibility.Protected ? null : OnClass(receiver, owner, takes)
            : (owner is AbstractType contract
                ? OnArgument(index.Receiver, contract, selected, index.ReceiverPath, (nearer, substitution, answer) => Takes(nearer, answer, index, substitution)) : null)
                ?? OnAbstract(receiver, owner, index.ReceiverPath, takes) ?? AmongClosings(index);

        bool takes(MemberType nearer, TypeSubstitution substitution)
        {
            return Takes(nearer, selected, index, substitution);
        }
    }

    public static IMistType? AmongClosings(IndexExpression index)
    {
        if(index is not { Indexer: { Modifiers.IsStatic: false, DeclaringType: AbstractType owner } } || SlotReads.Receiving(index.Receiver.Type) is not TypeParameter parameter
            || (Received(index.Receiver) is var closed && Definition(closed) is not AbstractType)
            || QualifiedCall.Named(parameter, owner, index.ReceiverPath) is not { } named)
        {
            return null;
        }

        var position = index.FromEnd is { } counted ? new Argument(counted.Count.Type, MayNarrow: false) : Argument.Of(index.Index);
        var reached = AbstractInheritance.Reached([closed], interner: null).ToList();
        return reached.Exists(each => !ContextKeys.Same(each.Type, named) && (!ReferenceEquals(each.Definition, owner) || AbstractClosingEmitter.Slots(owner).Count == 0)
                && each.Definition.IndexersList.Exists(rival => Takes(rival.ParametersList, [position], TypeSubstitution.ForReceiver(each.Type as ConstructedType))))
            ? reached.Find(each => ContextKeys.Same(each.Type, named)).Type : null;
    }

    private static bool Takes(MemberType nearer, object? selected, IndexExpression index, TypeSubstitution substitution)
    {
        return nearer.IndexersList.Exists(candidate => !ReferenceEquals(candidate, selected)
            && Takes(candidate.ParametersList, [Argument.Of(index.Index)], substitution));
    }

    public static IMistType? Closing(InvocationExpression call)
    {
        return call.Receiver is MemberAccessExpression access && call is { Method: { } selected, DefaultClosing: null }
            ? OnParameter(access.Receiver, selected, call.ReceiverPath, [.. call.Arguments.Select(Argument.Of)]) : null;
    }

    public static IMistType? Closing(FunctionReferenceExpression group)
    {
        return group is { Receiver: { } receiver, DefaultClosing: null }
            ? OnParameter(receiver, group.Method, group.ReceiverPath, [.. group.Method.ParametersList.Select(Argument.Of)]) : null;
    }

    public static bool IsProtected(IMistType? receiver, Method selected, IReadOnlyList<Argument> arguments)
    {
        if(receiver is null || selected is not { Modifiers.Accessibility: Accessibility.Protected, DeclaringBlock: null, DeclaringType: ClassType })
        {
            return false;
        }

        if(!selected.Modifiers.IsClrProjected && !EmissionNativeSlots.Fills(selected))
        {
            return !selected.Modifiers.IsStatic && HiddenBaseCall.ReceiverType(receiver, selected) is not null;
        }

        foreach(var (candidate, _, substitution) in Chain(receiver))
        {
            if(candidate.Assembly is not { HasMistSource: true })
            {
                return false;
            }

            if(candidate.MethodsList.Exists(nearer => nearer.Name == selected.Name && !ReferenceEquals(nearer, selected)
                && !EmissionNativeSlots.Fills(nearer) && Takes(nearer.ParametersList, arguments, substitution)))
            {
                return true;
            }
        }

        return false;
    }

    public static bool IsProtected(IndexExpression index)
    {
        return index is { Slice: null, FromEnd: null, Indexer: { Modifiers: { IsStatic: false, Accessibility: Accessibility.Protected }, DeclaringType: ClassType owner } selected }
            && OnClass(Received(index.Receiver), owner, (nearer, substitution) => Takes(nearer, selected, index, substitution)) is not null;
    }

    private static IEnumerable<(ConcreteType Type, IMistType Reached, TypeSubstitution Substitution)> Chain(IMistType receiver)
    {
        return ConformanceAnalyzer.ReceiverChain(DefaultSlots.ConcreteReceiver(receiver));
    }

    private static IMistType? OnParameter(Expression receiver, Method selected, IReadOnlyList<ConstructedType> path, IReadOnlyList<Argument> arguments)
    {
        if(SlotReads.Receiving(receiver.Type) is not TypeParameter || selected is not { Modifiers.IsStatic: false, DeclaringBlock: null })
        {
            return null;
        }

        if(selected is { Modifiers.Accessibility: not Accessibility.Protected, DeclaringType: ClassType bound })
        {
            return OnClass(Received(receiver), bound, (nearer, substitution) => nearer.PropertiesList.Exists(property => property.Name == selected.Name)
                || nearer.MethodsList.Exists(candidate => candidate.Name == selected.Name && Takes(candidate.ParametersList, arguments, substitution)));
        }

        if(selected.DeclaringType is not AbstractType owner)
        {
            return null;
        }

        if(QualifiedCall.NamedInCopy(receiver, selected, path) is { } called)
        {
            var closed = Received(receiver);
            var takers = ConformanceAnalyzer.ReceiverChain(closed).Sum(link => link.Type.MethodsList.Count(candidate => candidate.Name == called && Takes(candidate.ParametersList, arguments, link.Substitution)));
            return takers > 1 && QualifiedCall.ClosingInCopy((TypeParameter)SlotReads.Receiving(receiver.Type), closed, owner, path) is { } reached
                ? QualifiedCall.Spelled(reached.Closing, (MemberType)Definition(closed), closed) : null;
        }

        var name = Spelled(selected);
        return OnArgument(receiver, owner, selected, path, (nearer, substitution, answer) => nearer.PropertiesList.Exists(property => property.Name == selected.Name) || takes(nearer, substitution, answer))
            ?? OnAbstract(Received(receiver), owner, path, (nearer, substitution) => takes(nearer, substitution, null));

        bool takes(MemberType nearer, TypeSubstitution substitution, object? answer)
        {
            return nearer.MethodsList.Exists(candidate => candidate.Name == selected.Name && !ReferenceEquals(candidate, answer)
                && Spelled(candidate) == name && Takes(candidate.ParametersList, arguments, substitution));
        }
    }

    private static IMistType? OnArgument(
        Expression receiver, AbstractType owner, object selected, IReadOnlyList<ConstructedType> path, Func<MemberType, TypeSubstitution, object?, bool> takes)
    {
        var closed = Received(receiver);
        if(SlotReads.Receiving(receiver.Type) is not TypeParameter parameter || Definition(closed) is not ConcreteType type
            || QualifiedCall.ClosingInCopy(parameter, closed, owner, path) is not var (closing, substitution))
        {
            return null;
        }

        var answer = Answer(closed, selected, substitution);
        foreach(var (nearer, _, reached) in ConformanceAnalyzer.ReceiverChain(closed))
        {
            if(takes(nearer, reached, answer))
            {
                return QualifiedCall.Spelled(closing, type, closed);
            }

            if(ReferenceEquals((answer as Method)?.DeclaringType ?? (answer as Indexer)?.DeclaringType, nearer))
            {
                return null;
            }
        }

        return null;
    }

    private static object? Answer(IMistType closed, object selected, TypeSubstitution substitution)
    {
        var fillers = ConformanceAnalyzer.Fillers(closed).ToList();
        return selected is Indexer slot
            ? fillers.Find(filler => filler.Indexer is { } own && SlotSignatures.Answers(slot, own, substitution, filler.Substitution, interner: null))?.Indexer
            : ConformanceAnswers.Method(EmissionFlow.Graphs.Clones, ((Method)selected).SourceDeclaration ?? (Method)selected, substitution, fillers, mappings: null, interner: null)?.Member;
    }

    private static string Spelled(Method method)
    {
        return AbstractDispatch.DistinctName(method) ?? method.Name;
    }

    private static IMistType Received(Expression receiver)
    {
        return ConversionRelation.Unrefined(TypeNameEmitter.Closed(SlotReads.Receiving(receiver.Type)));
    }

    private static IMistType? OnClass(IMistType receiver, MemberType owner, Func<MemberType, TypeSubstitution, bool> takes)
    {
        var hidden = false;

        foreach(var (candidate, reached, substitution) in Chain(receiver))
        {
            if(ReferenceEquals(candidate, owner))
            {
                return hidden ? reached : null;
            }

            hidden |= takes(candidate, substitution);
        }

        return null;
    }

    private static IMistType? OnAbstract(
        IMistType receiver, MemberType owner, IReadOnlyList<ConstructedType> path, Func<MemberType, TypeSubstitution, bool> takes)
    {
        if(Definition(receiver) is ConcreteType || ReferenceEquals(Definition(receiver), owner))
        {
            return null;
        }

        var reached = AbstractInheritance.Reached(AbstractDispatch.Bounds(receiver), interner: null).ToList();
        if(!reached.Exists(nearer => !ReferenceEquals(nearer.Definition, owner) && takes(nearer.Definition, TypeSubstitution.ForReceiver(nearer.Type as ConstructedType))
            && AbstractInheritance.Reached([nearer.Type], interner: null).Any(above => ReferenceEquals(above.Definition, owner))))
        {
            return null;
        }

        var closings = reached.Where(each => ReferenceEquals(each.Definition, owner)).Select(each => each.Type)
            .DistinctBy(closing => closing.FullyQualifiedName, StringComparer.Ordinal).ToList();
        var selected = closings.Count > 1 && path.Count > 0
            ? TypeSubstitution.ForPath(receiver as ConstructedType, [.. path.Take(path.Count - 1)], interner: null).Apply(path[^1], interner: null).FullyQualifiedName
            : null;
        return closings.Find(closing => closing.FullyQualifiedName == selected) ?? closings.FirstOrDefault();
    }

    private static bool Takes(IReadOnlyList<Parameter> parameters, IReadOnlyList<Argument> arguments, TypeSubstitution substitution)
    {
        var fixedCount = parameters.Count(parameter => !parameter.IsFlattened);
        return arguments.Count >= parameters.Count(parameter => !parameter.IsFlattened && !parameter.HasNativeDefault)
            && (arguments.Count <= fixedCount || fixedCount < parameters.Count)
            && arguments.Zip(parameters.Take(fixedCount)).All(pair => MayTake(pair.First, substitution.Apply(pair.Second.Type, interner: null)));
    }

    private static bool MayTake(Argument argument, IMistType parameter)
    {
        var from = ConversionRelation.Unrefined(TypeNameEmitter.Closed(argument.Type));
        var to = ConversionRelation.Unrefined(TypeNameEmitter.Closed(parameter));
        return from is not ConcreteType || to is not ConcreteType
            || (argument.MayNarrow && OperatorAdmissibility.IsNumeric(from) && (OperatorAdmissibility.IsNumeric(to) || to is EnumType))
            || ConversionRelation.IsImplicit(from, to);
    }

    private static IMistType Definition(IMistType type)
    {
        return type is ConstructedType constructed ? constructed.Definition : type;
    }

    internal readonly record struct Argument(IMistType Type, bool MayNarrow)
    {
        public static Argument Of(Expression value)
        {
            return new Argument(value.Type, BodyEmitter.IsCSharpConstant(value) || OverloadPinning.IntegralSwitch(value) is not null);
        }

        public static Argument Of(Parameter parameter)
        {
            return new Argument(parameter.Type, MayNarrow: false);
        }
    }
}