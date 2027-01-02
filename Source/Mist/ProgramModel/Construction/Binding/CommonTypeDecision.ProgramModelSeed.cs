using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Construction.Binding;

public interface ICommonTypeContext
{
    int Count { get; }
    IMistType Type(int index);
    bool IsFailed(int index);
    bool IsTupleLiteral(int index);
    bool AcceptsTuple(int index, IMistType target);
    IMistType FailureType { get; }
    bool IsError(IMistType written);
    IMistType Normalized(IMistType written);
    bool IsIdentity(IMistType left, IMistType right);
    bool IsImplicit(IMistType source, IMistType target);
    bool IsFree(IMistType source, IMistType target);
    bool IsNarrower(IMistType source, IMistType target);
    IReadOnlyList<CommonTypeTarget> DeclaredOn(IMistType written);
    IMistType? EnumUnderlying(IMistType written);
    IReadOnlyList<IMistType> Bases(IMistType written);
    int PrimitiveCount { get; }
    bool WidensNumerically(IMistType source, int primitive);
    IMistType Primitive(int index);
}

public readonly struct CommonTypeTarget
{
    public IMistType Result { get; }
    public bool IsImplicit { get; }

    public CommonTypeTarget(IMistType result, bool isImplicit)
    {
        Result = result;
        IsImplicit = isImplicit;
    }
}

public readonly struct CommonTypeDisagreement
{
    public IMistType First { get; }
    public IMistType Other { get; }

    public CommonTypeDisagreement(IMistType first, IMistType other)
    {
        First = first;
        Other = other;
    }
}

public static class CommonTypeDecision
{
    public static IMistType? Infer(ICommonTypeContext context)
    {
        var sound = new List<int>();
        for(var i = 0; i < context.Count; i++)
        {
            if(!context.IsFailed(i))
            {
                sound.Add(i);
            }
        }

        if(sound.Count == 0)
        {
            return context.FailureType;
        }

        var first = context.Type(sound[0]);
        var identical = true;
        foreach(var index in sound)
        {
            var written = context.Type(index);
            if(context.IsError(written))
            {
                return context.FailureType;
            }

            identical = identical && ReferenceEquals(first, written);
        }

        if(identical)
        {
            return first;
        }

        var candidates = new List<IMistType>();
        var sources = new List<IMistType>();
        var pending = new Queue<IMistType>();
        foreach(var index in sound)
        {
            var source = context.Normalized(context.Type(index));
            sources.Add(source);
            pending.Enqueue(source);
        }

        foreach(var source in sources)
        {
            foreach(var conversion in context.DeclaredOn(source))
            {
                if(conversion.IsImplicit)
                {
                    pending.Enqueue(conversion.Result);
                }
            }
        }

        while(pending.Count > 0)
        {
            var queued = pending.Dequeue();
            var candidate = context.Normalized(queued);
            if(!context.IsError(candidate) && !Contains(candidates, candidate, context))
            {
                candidates.Add(candidate);
                EnqueueWider(candidate, pending, context);
                for(var i = 0; i < context.PrimitiveCount; i++)
                {
                    if(context.WidensNumerically(candidate, i))
                    {
                        pending.Enqueue(context.Primitive(i));
                    }
                }
            }
        }

        var applicable = Applicable(candidates, sound, context, false);
        if(applicable.Count == 0 && HasTuple(sound, context))
        {
            applicable = Applicable(candidates, sound, context, true);
        }

        IMistType? best = null;
        var count = 0;
        foreach(var candidate in applicable)
        {
            var beaten = false;
            foreach(var other in applicable)
            {
                if(Precedes(other, candidate, context) && !Precedes(candidate, other, context))
                {
                    beaten = true;
                    break;
                }
            }

            if(!beaten)
            {
                best = candidate;
                count++;
            }
        }

        if(count == 1)
        {
            return best;
        }

        return null;
    }

    public static CommonTypeDisagreement? Disagreement(ICommonTypeContext context)
    {
        IMistType? first = null;
        for(var i = 0; i < context.Count; i++)
        {
            if(!context.IsFailed(i))
            {
                var written = context.Type(i);
                if(first is IMistType present)
                {
                    if(!Same(present, written, context))
                    {
                        return new CommonTypeDisagreement(present, written);
                    }
                }
                else
                {
                    first = written;
                }
            }
        }

        return null;
    }

    private static bool Contains(IReadOnlyList<IMistType> candidates, IMistType candidate, ICommonTypeContext context)
    {
        foreach(var existing in candidates)
        {
            if(Same(existing, candidate, context))
            {
                return true;
            }
        }

        return false;
    }

    private static bool Same(IMistType left, IMistType right, ICommonTypeContext context)
    {
        return ReferenceEquals(left, right) || context.IsIdentity(left, right);
    }

    private static bool Precedes(IMistType narrower, IMistType wider, ICommonTypeContext context)
    {
        return context.IsFree(narrower, wider) || context.IsNarrower(narrower, wider);
    }

    private static List<IMistType> Applicable(IReadOnlyList<IMistType> candidates, IReadOnlyList<int> sound, ICommonTypeContext context, bool tuples)
    {
        var applicable = new List<IMistType>();
        foreach(var candidate in candidates)
        {
            var accepted = true;
            foreach(var index in sound)
            {
                var source = context.Type(index);
                if(!Same(source, candidate, context) && !context.IsImplicit(source, candidate)
                    && !(tuples && context.IsTupleLiteral(index) && context.AcceptsTuple(index, candidate)))
                {
                    accepted = false;
                    break;
                }
            }

            if(accepted)
            {
                applicable.Add(candidate);
            }
        }

        return applicable;
    }

    private static bool HasTuple(IReadOnlyList<int> sound, ICommonTypeContext context)
    {
        foreach(var index in sound)
        {
            if(context.IsTupleLiteral(index))
            {
                return true;
            }
        }

        return false;
    }

    private static void EnqueueWider(IMistType candidate, Queue<IMistType> pending, ICommonTypeContext context)
    {
        if(candidate is ITypeParameter parameter)
        {
            foreach(var constraint in parameter.Constraints)
            {
                if(constraint is ITypeConstraint bound)
                {
                    pending.Enqueue(bound.ConstraintType);
                }
            }
        }
        else if(candidate is IRefinedType refined)
        {
            pending.Enqueue(refined.BaseType);
        }
        else if(context.EnumUnderlying(candidate) is { } underlying)
        {
            pending.Enqueue(underlying);
        }
        else
        {
            foreach(var wider in context.Bases(candidate))
            {
                pending.Enqueue(wider);
            }
        }
    }
}