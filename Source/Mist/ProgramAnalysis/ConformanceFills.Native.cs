using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

internal sealed partial class ConformanceFills
{
    private IEnumerable<SlotFill> NativeFills(CloneDerivation clones, TypeInterner interner)
    {
        foreach(var fill in NativeSlotFills.Of(Receiver, interner))
        {
            var target = fill.Slot.Member is Method slot && fill.Filler.Member is Method method
                ? SlotSignatures.Closing(slot, method, fill.Inheritance) : fill.Inheritance;
            yield return new SlotFill(fill.Slot, fill.Filler, TypeSubstitution.Empty, target, SlotDispatch.NativeOverride);
        }

        foreach(var (_, slot, answer, _) in Methods().Where(each => IsDotNet(each.Abstract)))
        {
            yield return new SlotFill(new(slot), new(answer.Member), answer.Source, answer.Target, answer.Dispatch);
        }

        foreach(var (_, fill) in Properties().Where(each => IsDotNet(each.Abstract)))
        {
            yield return fill;
        }

        var chain = ConformanceAnalyzer.ReceiverChain(Receiver).ToList();
        var methods = chain.SelectMany(entry => entry.Type.MethodsList.Concat(entry.Type.OperatorsList).Concat(entry.Type.CastOperatorsList)
            .Where(method => IsPublicStatic(method.Modifiers)).Select(method => (Member: method, entry.Substitution)));
        var properties = chain.SelectMany(entry => entry.Type.PropertiesList.Where(property => IsPublicStatic(property.Modifiers))
            .Select(property => (Member: property, entry.Substitution)));

        foreach(var (reached, _) in paths.Where(path => IsDotNet(path.Slots.Contract)))
        {
            var contract = reached.Contract;
            var substitution = reached.Substitution;
            var slots = contract.MethodsList.Concat(contract.OperatorsList).Concat(contract.CastOperatorsList);
            foreach(var slot in slots.Where(method => method.IsClrStaticInterfaceSlot))
            {
                var (member, source) = methods.FirstOrDefault(candidate => MatchesStaticMethod(slot, candidate.Member)
                    && SlotSignatures.AnswersForClrDispatch(clones, slot, candidate.Member, substitution, candidate.Substitution, interner));
                if(member is not null)
                {
                    yield return new SlotFill(new(slot), new(member), source, SlotSignatures.Closing(slot, member, substitution), SlotDispatch.StaticInterface);
                }
            }

            foreach(var slot in contract.PropertiesList.Where(property => IsStaticSlot(property.Getter) || IsStaticSlot(property.Setter)))
            {
                var (member, source) = properties.FirstOrDefault(candidate => candidate.Member.Name == slot.Name
                    && SlotSignatures.SameReturnPassing(slot.Modifiers, candidate.Member.Modifiers)
                    && AnswersStaticAccessor(slot.Getter, candidate.Member.Getter)
                    && AnswersStaticAccessor(slot.Setter, candidate.Member.Setter)
                    && SlotSignatures.AgreeForClrDispatch(
                        substitution.Apply(slot.Type, interner), candidate.Substitution.Apply(candidate.Member.Type, interner)));
                if(member is not null)
                {
                    yield return new SlotFill(new(slot), new(member), source, substitution, SlotDispatch.StaticInterface);
                }
            }
        }
    }

    private static bool MatchesStaticMethod(Method slot, Method member)
    {
        return (slot, member) switch
        {
            (CastOperator left, CastOperator right) => left.IsImplicit == right.IsImplicit,
            (Operator left, Operator right) => left.Kind == right.Kind,
            _ => slot.GetType() == member.GetType() && slot.Name == member.Name,
        };
    }

    private static bool IsPublicStatic(MemberModifiers modifiers)
    {
        return modifiers is { Accessibility: Accessibility.Public, IsStatic: true };
    }

    private static bool IsStaticSlot(PropertyAccessor? accessor)
    {
        return accessor is { IsClrStaticInterfaceSlot: true };
    }

    private static bool AnswersStaticAccessor(PropertyAccessor? slot, PropertyAccessor? member)
    {
        return slot is not { IsClrStaticInterfaceSlot: true } || (member is { Accessibility: Accessibility.Public } && member.IsInit == slot.IsInit);
    }

    private static bool IsDotNet(AbstractType abstractType)
    {
        return abstractType.Assembly.Kind == MistAssemblyKind.Ambient;
    }
}