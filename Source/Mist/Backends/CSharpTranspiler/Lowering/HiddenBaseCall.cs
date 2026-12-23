using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The type a receiver is written as where C# would stop at a nearer declaration of the name. C# keeps an overload of a base
/// type only where no nearer type declares an applicable one, while Mist weighs every inherited overload together
/// (method-overloading Requirements 3.6 and 5.3).
/// </summary>
internal static class HiddenBaseCall
{
    public static IMistType? ReceiverType(Expression receiver, Method? selected)
    {
        return receiver is ThisExpression && DefaultMemberDuplication.Written is { Type: var type }
            ? RestatedOn(type, selected)
            : ReceiverType(receiver.Type, selected);
    }

    public static IMistType? ReceiverType(IMistType receiver, Method? selected)
    {
        if(DefaultMemberDuplication.Written is { Type: var type } && ReferenceEquals(Definition(receiver), type)
            && RestatedOn(type, selected) is { } declaring)
        {
            return declaring;
        }

        var closingClass = AbstractDispatch.Bounds(receiver).FirstOrDefault(bound =>
            (bound is ConstructedType constructed ? constructed.Definition : bound) is ClassType);

        if(selected is null || selected.Modifiers.IsIntrinsic)
        {
            return null;
        }

        var start = OptionalUnion.InnerType(receiver) ?? receiver;
        var concrete = closingClass ?? DefaultSlots.ConcreteReceiver(start);
        var restating = RestatingClass(concrete, selected);

        if((selected.DeclaringType as ClassType ?? AbstractDispatch.Restating(selected, closingClass) as ClassType ?? restating) is not { } owner)
        {
            return null;
        }

        var checkDeclarations = !selected.Modifiers.IsClrProjected
            && (closingClass is not null || ReferenceEquals(concrete, start));
        var hiddenByDeclaration = false;
        var hiddenByDefault = false;

        foreach(var (candidate, reached, _) in ConformanceAnalyzer.ReceiverChain(concrete))
        {
            if(ReferenceEquals(candidate, owner))
            {
                return hiddenByDeclaration || (hiddenByDefault && (restating is not null || ConformanceAnswers.FillsSlot(concrete, selected)))
                    ? TypeNameEmitter.Closed(reached) : null;
            }

            if(checkDeclarations)
            {
                hiddenByDeclaration |= candidate.MethodsList.Exists(method => method.Name == selected.Name)
                    || candidate.PropertiesList.Exists(property => property.Name == selected.Name)
                    || candidate.FieldsList.Exists(field => field.Name == selected.Name)
                    || DefaultMemberDuplication.For(candidate, candidate.MethodsList).Exists(restated =>
                        restated.Method.Name == selected.Name && AbstractDispatch.Dispatched(restated.Method));
            }

            if(!hiddenByDeclaration && !hiddenByDefault && !selected.Modifiers.IsStatic
                && candidate is ClassType { Assembly.Kind: not MistAssemblyKind.Ambient, BaseAbstractTypes.Count: > 0 })
            {
                hiddenByDefault = DefaultMemberDuplication.For(candidate, candidate.MethodsList)
                    .Exists(entry => !entry.Explicit && entry.Method.Name == selected.Name);
            }
        }

        return null;
    }

    private static IMistType? RestatedOn(ConcreteType type, Method? selected)
    {
        return type is ClassType && selected is not null && QualifiedCall.Through(type, selected) is null
            && RestatedCalls.Answer(selected) is { DeclaringType: ClassType declaring } answer && !ReferenceEquals(declaring, type)
                ? ReceiverType((IMistType)type, answer) : null;
    }

    private static IMistType Definition(IMistType type)
    {
        return type is ConstructedType constructed ? constructed.Definition : type;
    }

    /// <summary>
    /// The class whose public copy of a default answers a call on <paramref name="concrete"/>. A member that fills the
    /// slot answers instead of the default, and a copy under a generated name cannot be hidden, so neither has one.
    /// </summary>
    private static ClassType? RestatingClass(IMistType concrete, Method selected)
    {
        var slot = selected.SourceDeclaration ?? selected;

        if(slot is not { Body: not null, Modifiers.IsStatic: false, DeclaringType: AbstractType } || AbstractDispatch.Dispatched(slot))
        {
            return null;
        }

        foreach(var (candidate, _, substitution) in ConformanceAnalyzer.ReceiverChain(concrete))
        {
            if(candidate is not ClassType owner
                || DefaultMemberDuplication.For(owner, owner.MethodsList).Find(entry => !entry.Explicit && ReferenceEquals(entry.Method, slot)) is not { } copy)
            {
                continue;
            }

            return copy.RoutedClosing || Filled(concrete, slot, substitution.Apply(copy.Closing, interner: null)) ? null : owner;
        }

        return null;
    }

    private static bool Filled(IMistType concrete, Method slot, IMistType closing)
    {
        var fillers = ConformanceAnalyzer.Fillers(concrete).ToList();

        return QualifiedAnswers.Reached(concrete).Any(reached => ContextKeys.Same(reached.Closing, closing)
            && ConformanceAnswers.Method(slot, reached.Substitution, fillers, reached.Conformance, interner: null, concrete, reached.Closing) is not null);
    }
}