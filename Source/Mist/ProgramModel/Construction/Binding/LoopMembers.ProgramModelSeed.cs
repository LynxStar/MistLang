using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.ProgramModel.Construction.Binding;

internal interface ILoopSteps
{
    LookupResult Find(IMistType declaring, string name);

    IReadOnlyList<IMethod>? MethodsOf(LookupResult found);

    ISequenceClosing ClosingOfMethod(IMistType receiver, LookupResult found, IMethod method);

    ISequenceClosing ClosingOfProperty(IMistType receiver, PropertyResult found);

    void RecordMethod(IMethod method, ISequenceClosing closing);

    void RecordProperty(PropertyResult found, ISequenceClosing closing);
}

internal sealed class LoopMembers
{
    public IMethod? GetEnumerator { get; }
    public IMethod? MoveNext { get; }
    public IProperty? Current { get; }

    private LoopMembers(IMethod? getEnumerator, IMethod? moveNext, IProperty? current)
    {
        GetEnumerator = getEnumerator;
        MoveNext = moveNext;
        Current = current;
    }

    public static LoopMembers? Of(IMistType collection, ILoopSteps steps)
    {
        var declaring = SequenceElements.Declaring(collection);
        if(declaring is IConcreteType concrete && concrete.Modifiers.IsIntrinsic)
        {
            return null;
        }

        var starting = steps.Find(declaring, "GetEnumerator");
        if(Parameterless(starting, steps) is IMethod getEnumerator)
        {
            var closing = steps.ClosingOfMethod(collection, starting, getEnumerator);
            steps.RecordMethod(getEnumerator, closing);
            var enumerator = closing.Apply(getEnumerator.ReturnType);
            var enumerating = SequenceElements.Declaring(enumerator);

            var moving = steps.Find(enumerating, "MoveNext");
            var moveNext = Parameterless(moving, steps);
            if(moveNext is IMethod advance)
            {
                steps.RecordMethod(advance, steps.ClosingOfMethod(enumerator, moving, advance));
            }

            if(steps.Find(enumerating, "Current") is PropertyResult reading)
            {
                steps.RecordProperty(reading, steps.ClosingOfProperty(enumerator, reading));
                return new LoopMembers(getEnumerator, moveNext, reading.Declared);
            }

            return new LoopMembers(getEnumerator, moveNext, null);
        }

        return null;
    }

    private static IMethod? Parameterless(LookupResult found, ILoopSteps steps)
    {
        if(steps.MethodsOf(found) is IReadOnlyList<IMethod> methods)
        {
            foreach(var method in methods)
            {
                if(method.Parameters.Count == 0 && !method.Modifiers.IsStatic)
                {
                    return method;
                }
            }
        }

        return null;
    }
}