using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal enum SubpatternRefusal
{
    None,
    Static,
    NotStorage,
}

internal readonly struct SubpatternStorage
{
    public IMistType? Type { get; }
    public LookupResult Found { get; }
    public bool IsReported { get; }

    public SubpatternStorage(IMistType? stored, LookupResult found, bool isReported)
    {
        Type = stored;
        Found = found;
        IsReported = isReported;
    }
}

internal interface IPropertySubpatternSteps
{
    SubpatternStorage Storage(int index, IMistType receiver);
    TypeResult ThroughReceiver(TypeResult slot, IMistType receiver);
    IMistType Expand(ITypeAlias alias);
    bool AnswersMembers(IMistType receiver);
    bool IsMethodGroup(LookupResult found);
    bool IsEnumMember(LookupResult found);
    void Refuse(int index, IMistType receiver, SubpatternRefusal refusal);
    bool? BindMember(int index, LookupResult found, IMistType stored, bool isMemberFailed, bool isFailed);
    void Declare(IMistType receiver, bool isFailed);
}

internal sealed class PropertySubpatterns
{
    public IMistType NarrowedType { get; }
    public bool IsFailed { get; }

    private PropertySubpatterns(IMistType narrowed, bool isFailed)
    {
        NarrowedType = narrowed;
        IsFailed = isFailed;
    }

    public static PropertySubpatterns? Bind(
        TypeResolution receiver, int count, IMistType error, IPropertySubpatternSteps steps, ITypeReading reading)
    {
        var matched = receiver.Type;
        var narrowed = matched;
        var failed = receiver.IsFailed;
        for(var i = 0; i < count; i++)
        {
            var storage = steps.Storage(i, matched);
            var found = storage.Found;
            if(found is TypeResult slot)
            {
                found = steps.ThroughReceiver(slot, matched);
            }

            var memberFailed = storage.IsReported;
            var stored = error;
            if(Stored(storage.Type, found, matched, error, steps, reading) is IMistType answered)
            {
                stored = answered;
            }
            else
            {
                if(!steps.AnswersMembers(matched))
                {
                    return null;
                }

                var refusal = RefusalOf(found, steps);
                if(refusal != SubpatternRefusal.None)
                {
                    steps.Refuse(i, matched, refusal);
                    memberFailed = true;
                }

                failed = failed || memberFailed;
                narrowed = error;
            }

            if(steps.BindMember(i, found, stored, memberFailed, receiver.IsFailed || memberFailed) is bool boundFailed)
            {
                failed = failed || boundFailed;
            }
            else
            {
                return null;
            }
        }

        steps.Declare(matched, receiver.IsFailed);
        return new PropertySubpatterns(narrowed, failed);
    }

    public static IMistType? DependentValue(LookupResult found, ITypeReading reading, IPropertySubpatternSteps steps)
    {
        if(found is TypeResult slot && slot.Type is ITypeParameter parameter
            && reading.IsDependent(parameter) && reading.PackKindOf(parameter) == TypePackKind.None)
        {
            if(parameter.Domain is ITypeAlias alias)
            {
                return steps.Expand(alias);
            }

            return parameter.Domain;
        }

        return null;
    }

    public static SubpatternRefusal RefusalOf(LookupResult found, IPropertySubpatternSteps steps)
    {
        if((found is FieldResult held && held.Declared.Modifiers.IsStatic)
            || (found is PropertyResult read && read.Declared.Modifiers.IsStatic))
        {
            return SubpatternRefusal.Static;
        }

        if(found is TypeResult || steps.IsMethodGroup(found) || steps.IsEnumMember(found))
        {
            return SubpatternRefusal.NotStorage;
        }

        return SubpatternRefusal.None;
    }

    private static IMistType? Stored(
        IMistType? storage, LookupResult found, IMistType matched, IMistType error, IPropertySubpatternSteps steps, ITypeReading reading)
    {
        if(storage is IMistType resolved)
        {
            return resolved;
        }

        if(DependentValue(found, reading, steps) is IMistType domain)
        {
            return domain;
        }

        if(reading.FormOf(matched) == TypeForm.Unknown || ReferenceEquals(matched, error))
        {
            return matched;
        }

        return null;
    }
}