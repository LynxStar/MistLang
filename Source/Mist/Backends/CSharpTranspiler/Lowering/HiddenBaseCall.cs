using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal static class HiddenBaseCall
{
    public static IMistType? ReceiverType(IMistType receiver, Method? selected)
    {
        var closingClass = AbstractDispatch.Bounds(receiver).FirstOrDefault(bound =>
            (bound is ConstructedType constructed ? constructed.Definition : bound) is ClassType);

        if(selected is null || (selected.Modifiers.IsIntrinsic && selected.DeclaringType is not ClassType))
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

        var checkDeclarations = closingClass is not null || ReferenceEquals(concrete, start);
        var foreign = selected.Modifiers.IsClrProjected || selected.Modifiers.IsIntrinsic;
        var hiddenByDeclaration = false;
        var hiddenByDefault = false;

        foreach(var (candidate, reached, _) in ConformanceAnalyzer.ReceiverChain(concrete))
        {
            if(ReferenceEquals(candidate, owner))
            {
                return hiddenByDeclaration || (hiddenByDefault && (restating is not null || ConformanceAnswers.FillsSlot(concrete, selected)))
                    ? TypeNameEmitter.Closed(reached) : null;
            }

            if(checkDeclarations && (!foreign || (selected.Modifiers.Accessibility == Accessibility.Public && candidate.Assembly.HasMistSource)))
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

    public static bool AddsThroughBase(NewExpression creation)
    {
        return creation.Initializer.Any(entry => entry.MemberName is null && ReceiverType(creation.Type, entry.Add) is not null);
    }

    public static string AddTarget(NewExpression creation, ObjectInitializerAssignment entry, string target)
    {
        return ReceiverType(creation.Type, entry.Add) is { } declaring ? $"(({TypeNameEmitter.Emit(declaring)}){target})" : target;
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