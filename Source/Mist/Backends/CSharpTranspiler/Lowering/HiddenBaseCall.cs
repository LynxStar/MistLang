using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal static class HiddenBaseCall
{
    public static IMistType? ReceiverType(IMistType receiver, Method? selected)
    {
        var closingClass = AbstractDispatch.Bounds(receiver).FirstOrDefault(bound =>
            (bound is ConstructedType constructed ? constructed.Definition : bound) is ClassType);

        if(selected is null || selected.Modifiers.IsIntrinsic
            || (selected.DeclaringType as ClassType ?? AbstractDispatch.Restating(selected, closingClass) as ClassType) is not { } owner)
        {
            return null;
        }

        var start = OptionalUnion.InnerType(receiver) ?? receiver;
        var concrete = closingClass ?? DefaultSlots.ConcreteReceiver(start);
        var checkDeclarations = !selected.Modifiers.IsClrProjected
            && (closingClass is not null || ReferenceEquals(concrete, start));
        var hiddenByDeclaration = false;
        var hiddenByDefault = false;

        foreach(var (candidate, reached, _) in ConformanceAnalyzer.ReceiverChain(concrete))
        {
            if(ReferenceEquals(candidate, owner))
            {
                return hiddenByDeclaration || (hiddenByDefault && ConformanceAnswers.FillsSlot(concrete, selected))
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
}