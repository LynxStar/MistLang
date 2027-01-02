using Mist.Generated;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal enum InitializerRefusal
{
    None,
    Static,
    NotStorage,
}

internal readonly struct InitializerStorage
{
    public IMistType? Type { get; }
    public LookupResult Found { get; }
    public bool IsReported { get; }

    public InitializerStorage(IMistType? stored, LookupResult found, bool isReported)
    {
        Type = stored;
        Found = found;
        IsReported = isReported;
    }
}

internal readonly struct InitializerMember
{
    public LookupResult Found { get; }
    public IConstructedType? Constructed { get; }
    public bool IsReported { get; }

    public InitializerMember(LookupResult found, IConstructedType? constructed, bool isReported)
    {
        Found = found;
        Constructed = constructed;
        IsReported = isReported;
    }
}

internal interface IInitializerChoice
{
    IMethod? Selected { get; }
    IMistType Close(IMistType declared);
    void Record(IReadOnlyList<IMistType> arguments);
    IFailureValue Convert();
    IFailureValue Retain();
}

internal interface IInitializerSteps
{
    InitializerStorage Storage(NamedPropertyAssignmentPropertyAssignmentNode entry);
    IReadOnlyList<IMethod>? Methods(LookupResult found);
    bool IsEnumMember(LookupResult found);
    bool IsTypeFailed(LookupResult found);
    void Refuse(NamedPropertyAssignmentPropertyAssignmentNode entry, InitializerRefusal refusal);
    void RefuseForm(PropertyAssignmentNode entry);
    void RefuseCall(PropertyAssignmentNode entry, IMistType stored);
    IFailureValue Value(ExpressionNode written);
    IFailureValue ValueFor(ExpressionNode written, IMistType? target, bool isFailed);
    IFailureValue Admit(IFailureValue value, IMistType? target);
    IFailureValue Convert(IFailureValue value, IMistType? target);
    IFailureValue Own(IFailureValue value, LookupResult found);
    InitializerMember FindAdd(PropertyAssignmentNode entry);
    IInitializerChoice Choose(PropertyAssignmentNode entry, InitializerMember add, IFailureValue value);
    void Assign(
        NamedPropertyAssignmentPropertyAssignmentNode entry, IFailureValue value, IMistType? target, LookupResult found, bool isTargetFailed);
    void Append(
        PropertyAssignmentNode entry, IFailureValue value, IInitializerChoice? selected, IReadOnlyList<IMistType>? parameterTypes, bool isTargetFailed);
}

internal static class ObjectInitializers
{
    public static PropertyAssignmentListNode? Entries(PropertyInitializerBlockNode? block)
    {
        if(block is PropertyInitializerBlockNode written)
        {
            return written.Assignments;
        }

        return null;
    }

    public static void Bind(PropertyAssignmentListNode entries, IInitializerSteps steps)
    {
        BindEntry(entries.PropertyAssignment, steps);
        foreach(var entry in entries.PropertyAssignments)
        {
            BindEntry(entry, steps);
        }
    }

    private static void BindEntry(PropertyAssignmentNode entry, IInitializerSteps steps)
    {
        if(entry is NamedPropertyAssignmentPropertyAssignmentNode named)
        {
            Assign(named, steps);
        }
        else if(entry is CollectionElementAssignmentPropertyAssignmentNode element)
        {
            Collect(element, steps);
        }
        else
        {
            steps.RefuseForm(entry);
        }
    }

    private static void Assign(NamedPropertyAssignmentPropertyAssignmentNode entry, IInitializerSteps steps)
    {
        var storage = steps.Storage(entry);
        var found = storage.Found;
        var target = storage.Type;
        var targetFailed = storage.IsReported;
        if(target is null && !targetFailed)
        {
            var refusal = RefusalOf(found, steps);
            if(refusal != InitializerRefusal.None)
            {
                steps.Refuse(entry, refusal);
                targetFailed = true;
            }
        }

        var bound = steps.ValueFor(entry.Value, target, target is not null && steps.IsTypeFailed(found));
        var converted = steps.Convert(steps.Admit(bound, target), target);
        steps.Assign(entry, steps.Own(converted, found), target, found, targetFailed);
    }

    private static void Collect(CollectionElementAssignmentPropertyAssignmentNode entry, IInitializerSteps steps)
    {
        var value = steps.Value(entry.Value);
        var add = steps.FindAdd(entry);
        if(!HoldsMethods(add.Found, steps))
        {
            if(!add.IsReported && StorageType(add.Found) is IMistType stored)
            {
                steps.RefuseCall(entry, stored);
            }

            steps.Append(entry, value, null, null, true);
            return;
        }

        var choice = steps.Choose(entry, add, value);
        if(choice.Selected is IMethod selected)
        {
            var arguments = new List<IMistType>(selected.TypeParameters.Count);
            foreach(var parameter in selected.TypeParameters)
            {
                arguments.Add(choice.Close(parameter));
            }

            choice.Record(arguments);
            var parameterTypes = new List<IMistType>(selected.Parameters.Count);
            foreach(var parameter in selected.Parameters)
            {
                parameterTypes.Add(choice.Close(parameter.Type));
            }

            steps.Append(entry, choice.Convert(), choice, parameterTypes, false);
            return;
        }

        steps.Append(entry, choice.Retain(), null, null, false);
    }

    private static bool HoldsMethods(LookupResult found, IInitializerSteps steps)
    {
        return steps.Methods(found) is IReadOnlyList<IMethod> methods && methods.Count > 0;
    }

    public static IMistType? StorageType(LookupResult found)
    {
        if(found is FieldResult held)
        {
            return held.Declared.Type;
        }

        if(found is PropertyResult read)
        {
            return read.Declared.Type;
        }

        return null;
    }

    // Names the kinds that exist and cannot be assigned, since lookup has already reported a missing or ambiguous member.
    public static InitializerRefusal RefusalOf(LookupResult found, IInitializerSteps steps)
    {
        if((found is FieldResult held && held.Declared.Modifiers.IsStatic)
            || (found is PropertyResult read && read.Declared.Modifiers.IsStatic))
        {
            return InitializerRefusal.Static;
        }

        if(found is TypeResult || steps.Methods(found) is not null || steps.IsEnumMember(found))
        {
            return InitializerRefusal.NotStorage;
        }

        return InitializerRefusal.None;
    }
}