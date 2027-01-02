using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal interface IReturnLengthSteps
{
    IEqualityComparer<IMistType> Identity { get; }
    bool AnyHeld(IMistType subject);
    IMistType Rewrite(IMistType subject, Func<IMistType, IMistType> replace);
    bool IsHeld(IMistType subject);
    string HeldName(IMistType held);
    IMistType HeldDomain(IMistType held);
    int ParameterCount { get; }
    string ParameterName(int position);
    int ArgumentCount { get; }
    int WrittenCount { get; }
    string Written(int position, string fallback);
    IMistType Unknown(IMistType domain);
    IReadOnlyList<ITypeParameter>? ArraySlots();
    bool IsDependent(ITypeParameter slot);
    IMistType? Capture(int position, ITypeParameter slot, string spelled);
}

internal sealed class ReturnLengthSelection
{
    private readonly IReturnLengthSteps steps;
    private readonly Dictionary<IMistType, IMistType> made;

    private ReturnLengthSelection(IReturnLengthSteps steps)
    {
        this.steps = steps;
        made = new Dictionary<IMistType, IMistType>(steps.Identity);
    }

    public static IMistType Close(IMistType subject, IReturnLengthSteps steps)
    {
        if(!steps.AnyHeld(subject))
        {
            return subject;
        }

        var selection = new ReturnLengthSelection(steps);
        return steps.Rewrite(subject, selection.Replace);
    }

    private IMistType Replace(IMistType part)
    {
        if(!steps.IsHeld(part))
        {
            return part;
        }

        if(!made.ContainsKey(part))
        {
            made[part] = Captured(part);
        }

        return made[part];
    }

    private IMistType Captured(IMistType held)
    {
        var name = steps.HeldName(held);
        var position = -1;
        for(var i = 0; i < steps.ParameterCount; i++)
        {
            if(StringComparer.Ordinal.Equals(steps.ParameterName(i), name))
            {
                position = i;
                break;
            }
        }

        var fallback = steps.Unknown(steps.HeldDomain(held));
        if(position < 0 || position >= steps.ArgumentCount)
        {
            return fallback;
        }

        var spelled = position < steps.WrittenCount ? steps.Written(position, name) : name;
        if(steps.ArraySlots() is IReadOnlyList<ITypeParameter> slots && slots.Count == 2 && steps.IsDependent(slots[1]))
        {
            if(steps.Capture(position, slots[1], spelled) is IMistType captured)
            {
                return captured;
            }
        }

        return fallback;
    }
}