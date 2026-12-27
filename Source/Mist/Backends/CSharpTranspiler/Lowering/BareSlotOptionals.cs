using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// Whether a program can spell the optional of an associated type slot as the slot's bare C# parameter though a conformer
/// fills the slot with a value. C# runs such a program as long as every optional over the parameter is present, so the
/// bare spelling fails only where the empty value is read in code that keeps the parameter, or where closed code, which
/// spells the optional itself, meets the interface: a conformer that states the slot's member, or a call a cast takes to it.
/// A .NET member that answers an element, as <c>FirstOrDefault</c> and <c>TryGetValue</c> do, reads the empty value too where none is there.
/// </summary>
internal sealed class BareSlotOptionals(ProgramModelClass model, HashSet<TypeSlot> valued)
{
    public bool Fail()
    {
        return EmittedSources.Types(model).OfType<ConcreteType>().Any(IsMisstated) || EmittedSources.Bodies(model).Any(Fails);
    }

    private bool IsMisstated(ConcreteType conformer)
    {
        IReadOnlyList<IMistType> closings = UnionSpecialization.Specializes(conformer) ? UnionSpecialization.InstancesOf(conformer) : [conformer];
        return closings.Any(closing => valued.Any(slot => Differs(slot, closing))
            && (AbstractInheritance.Reached(SlotLift.Reached(conformer), interner: null).Any(reached => HasStatedSlot(reached.Definition, slot => Differs(slot, closing)))
                || SlotFillers.Answers(EmissionFlow.Graphs.Clones, conformer, method => method.Body is not null && Names(method, slot => Differs(slot, closing))).Any()
                || DefaultMemberDuplication.For(conformer, conformer.MethodsList).Exists(entry =>
                    (AnswersInterface(entry, conformer) && Names(entry.Method, slot => Differs(slot, closing))) || CrossesInCopy(entry, conformer, closing as ConstructedType))));
    }

    private static bool HasStatedSlot(AbstractType contract, Func<TypeSlot, bool> asked)
    {
        return contract.MethodsList.Exists(method => (method.Body is null || UnionSpecialization.NamesCopyAtSlot(method)) && Names(method, asked))
            || contract.PropertiesList.Exists(property => SlotOptionals.Mentions(property.Type, asked))
            || contract.IndexersList.Exists(indexer => SlotOptionals.Mentions(indexer.Type, asked) || indexer.ParametersList.Exists(parameter => SlotOptionals.Mentions(parameter.Type, asked)));
    }

    private static bool AnswersInterface(RestatedDefault entry, ConcreteType conformer)
    {
        return entry.Explicit || entry.AnswersClosing || entry.RoutedClosing
            || (entry.GeneratedName is null && MemberAccessibility.Widest(entry.Method, conformer) != Accessibility.Public);
    }

    private static bool Names(Method method, Func<TypeSlot, bool> asked)
    {
        return MethodEmitter.SignatureTypes(method).Any(type => SlotOptionals.Mentions(type, asked));
    }

    private static bool Differs(TypeSlot slot, IMistType conformer)
    {
        if(Definition(conformer) is not { } concrete || TypeSlots.Filler(slot, concrete) is not { } written)
        {
            return false;
        }

        var filler = BodyEmitter.Unaliased(TypeSubstitution.ForReceiver(conformer as ConstructedType).Apply(written, interner: null));
        return !OptionalUnion.IsOptional(filler) && !TypeNameEmitter.IsHeldByReference(filler) && filler is not TypeParameter;
    }

    private static ConcreteType? Definition(IMistType type)
    {
        return ((type as ConstructedType)?.Definition ?? type) as ConcreteType;
    }

    private bool Fails(SourceRoot root)
    {
        var nodes = BodyWalker.DescendantsAndSelf(root.Root).ToList();
        return UnionSpecialization.ProducesAbsenceOf(nodes, IsKept)
            || nodes.OfType<InvocationExpression>().Any(YieldsElementOrNone)
            || (nodes.Exists(IsDefaultCall) && Copies(root).Any(copy => CrossesInCopy(nodes, copy)));
    }

    private bool IsKept(TypeParameter present)
    {
        if((present as TypeSlot ?? (present as AssociatedType)?.Slot) is not { } slot || !valued.Contains(slot))
        {
            return false;
        }

        while(present is AssociatedType associated)
        {
            present = associated.Receiver;
        }

        return present.DeclaringMethod is { } method ? !UnionSpecialization.Specializes(method)
            : present.DeclaringType is not { } type || !UnionSpecialization.Specializes(type);
    }

    private bool YieldsElementOrNone(InvocationExpression call)
    {
        if(call.Method is not { Modifiers.IsClrProjected: true } method)
        {
            return false;
        }

        var declared = method.SourceDeclaration ?? method;
        return (declared.ReturnType is TypeParameter && isKeptOptional(call.Type))
            || call.Arguments.Zip(declared.ParametersList).Any(pair => pair.Second is { Modifier.Direction: ByRefDirection.Out, Type: TypeParameter } && isKeptOptional(pair.First.Type));

        bool isKeptOptional(IMistType type)
        {
            return OptionalUnion.InnerType(BodyEmitter.Unaliased(type)) is TypeParameter present && IsKept(present);
        }
    }

    private bool IsDefaultCall(object node)
    {
        return Called(node) is var (_, method, _, _) && (method.SourceDeclaration ?? method) is { Body: not null, Modifiers.IsStatic: false, DeclaringType: AbstractType } slot
            && Names(slot, valued.Contains);
    }

    private static (Expression? Receiver, Method Method, IMistType? Closing, IReadOnlyList<ConstructedType> Path)? Called(object node)
    {
        return node switch
        {
            InvocationExpression { Method: { } method } call => ((call.Receiver as MemberAccessExpression)?.Receiver, method, call.DefaultClosing, call.ReceiverPath),
            FunctionReferenceExpression group => (group.Receiver, group.Method, group.DefaultClosing, group.ReceiverPath),
            _ => null,
        };
    }

    private static IEnumerable<(ConstructedType? Type, Method? Method, IReadOnlyList<IMistType> Arguments)> Copies(SourceRoot root)
    {
        IEnumerable<ConstructedType?> types = root.Owner is MemberType owner && UnionSpecialization.Specializes(owner) ? UnionSpecialization.InstancesOf(owner) : [null!];
        return root.Member is Method method && UnionSpecialization.Specializes(method)
            ? types.SelectMany(_ => UnionSpecialization.InstancesOf(method), (type, arguments) => (type, (Method?)method, arguments))
            : types.Select(type => (type, (Method?)null, (IReadOnlyList<IMistType>)[]));
    }

    private bool CrossesInCopy(List<object> nodes, (ConstructedType? Type, Method? Method, IReadOnlyList<IMistType> Arguments) copy)
    {
        using var type = copy.Type is null ? null : UnionSpecialization.For(copy.Type);
        using var method = copy.Method is null ? null : UnionSpecialization.For(copy.Method, copy.Arguments);
        var closing = copy.Method is null ? TypeSubstitution.Empty : UnionSpecialization.Closing(copy.Method, copy.Arguments);
        using var closed = TypeNameEmitter.Substituting(TypeSubstitution.ForReceiver(copy.Type).Extend(closing));
        return Crosses(nodes, self: null);
    }

    private bool CrossesInCopy(RestatedDefault entry, ConcreteType conformer, ConstructedType? instance)
    {
        var nodes = BodyWalker.DescendantsAndSelf(entry.Method.Body!).ToList();
        if(!nodes.Exists(IsDefaultCall))
        {
            return false;
        }

        using var type = instance is null ? null : UnionSpecialization.For(instance);
        using var copied = TypeNameEmitter.Substituting(TypeSubstitution.ForReceiver(instance));
        using var closed = TypeNameEmitter.Substituting(DefaultMemberDuplication.Closing(conformer, entry));
        using var qualified = entry.Explicit || entry.SelfName is not null ? null : QualifiedCall.Restating(conformer, entry.Method, entry.Path);
        using var writing = DefaultMemberDuplication.Writing(conformer, entry);
        return Crosses(nodes, (IMistType?)instance ?? conformer);
    }

    private bool Crosses(List<object> nodes, IMistType? self)
    {
        var tested = nodes.Select(Tested).OfType<Expression>().Select(Operands.Unwrapped).ToHashSet<object>(ReferenceEqualityComparer.Instance);
        return nodes.Exists(node => IsDefaultCall(node) && Crosses(node, self, tested.Contains(node)));
    }

    private static Expression? Tested(object node)
    {
        return node switch
        {
            IsPatternExpression test => test.Scrutinee,
            SwitchExpression choice => choice.Scrutinee,
            CoalesceExpression coalesce => coalesce.Left,
            MemberAccessExpression { IsConditional: true } access => access.Receiver,
            _ => null,
        };
    }

    private bool Crosses(object node, IMistType? self, bool isTested)
    {
        if(Reached(node, self) is not { } held)
        {
            return false;
        }

        var (_, method, _, _) = Called(node)!.Value;
        var slot = method.SourceDeclaration ?? method;
        var differing = valued.Where(each => Differs(each, held)).ToHashSet();
        return Names(slot, differing.Contains) && (node is not InvocationExpression call || (isTested && isWhole(slot.ReturnType))
            || Names(slot, each => differing.Contains(each) && TypeSlots.Filler(each, Definition(held)!) is UnionType)
            || MethodEmitter.SignatureTypes(slot).Any(type => !isWhole(type) && SlotOptionals.Mentions(type, differing.Contains))
            || call.Arguments.Zip(slot.ParametersList).Any(pair => isWhole(pair.Second.Type) && (HandsOptional(pair.First, self) || isRelayed(call))));

        bool isWhole(IMistType type)
        {
            return OptionalUnion.InnerType(type) is TypeSlot whole && differing.Contains(whole);
        }

        bool isRelayed(InvocationExpression call)
        {
            return !TypeNameEmitter.IsReferenceKind(held) && HiddenSlot.Closing(call) is not null;
        }
    }

    private bool HandsOptional(Expression argument, IMistType? self)
    {
        while(argument is ImplicitConversionExpression conversion)
        {
            argument = conversion.Operand;
        }

        return OptionalUnion.IsOptional(TypeNameEmitter.Closed(argument.Type)) && !(IsDefaultCall(argument) && Reached(argument, self) is not null);
    }

    private static IMistType? Reached(object node, IMistType? self)
    {
        var (receiver, method, selected, path) = Called(node)!.Value;
        if(QualifiedCall.OnSelf(receiver))
        {
            return self is not null && (!QualifiedCall.RestatesOn(receiver) || (QualifiedCall.ThroughSelectedDefault(self, method, selected, target: receiver) ?? QualifiedCall.Through(self, method, receiver, path)) is not null) ? self : null;
        }

        return QualifiedCall.IsConstrainedInCopy(receiver!.Type, method)
            || (node is InvocationExpression call ? HiddenSlot.Closing(call) : HiddenSlot.Closing((FunctionReferenceExpression)node)) is not null
            || QualifiedCall.ThroughSelectedDefault(receiver.Type, method, selected, target: receiver) is not null
            || QualifiedCall.Through(receiver.Type, method, receiver, path) is not null ? TypeNameEmitter.Closed(SlotReads.Receiving(receiver.Type)) : null;
    }
}