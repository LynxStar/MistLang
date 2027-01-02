using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Members;

internal interface IAttributeSignature
{
    bool HasFlattened { get; }

    int ParameterCount { get; }

    bool Accepts(int count);

    IMistType Whole(int count, int index);

    IMistType? Element(int count, int index);
}

internal interface IAttributeFacts
{
    bool IsFailed { get; }

    LookupResult Member(string name);

    IMistType Closed(LookupResult member, IMistType declared);

    IReadOnlyList<IConstructor> Constructors();

    bool Admits(IConstructor candidate, IMistType declaring);

    bool RefusesCreation(IConstructor candidate, IMistType declaring);

    IAttributeSignature Signature(IConstructor candidate);

    ArrayLiteralExpressionPrimaryNode? Literal(ExpressionNode written);

    IEnumType? Flags(IMistType slot);

    bool TakesFlagsLiteral(IMistType slot);

    bool TakesLiteral(IMistType slot);

    IFailureValue? Trial(ExpressionNode literal, IMistType? target);

    bool HoldsForeignElement(IFailureValue bound);

    IFailureValue Constant(IFailureValue argument);

    IMistType Underlying(IMistType subject);

    bool Converts(IMistType from, IMistType to);

    bool Implicit(IMistType from, IMistType to);

    bool ConstantFits(IFailureValue constant, IMistType from, IMistType to);

    bool IsNumeric(IMistType subject);

    bool? IsZeroLiteral(IFailureValue value);

    IFailureValue? Negated(IFailureValue value);

    bool FoldsToZero(IFailureValue value);
}

internal interface IAttributeRanking
{
    bool Select(IReadOnlyList<IConstructor> matching);

    void Refuse(IReadOnlyList<IConstructor> accessible);
}

internal readonly struct AttributeArgument
{
    public ExpressionNode? Literal { get; }

    public IFailureValue? Value { get; }

    public AttributeArgument(ExpressionNode? literal, IFailureValue? value)
    {
        Literal = literal;
        Value = value;
    }
}

internal sealed class AttributeTargeting
{
    private readonly IAttributeFacts facts;

    private readonly FailureProvenance failures;

    private readonly ITypeReading reading;

    public AttributeTargeting(IAttributeFacts facts, FailureProvenance failures, ITypeReading reading)
    {
        this.facts = facts;
        this.failures = failures;
        this.reading = reading;
    }

    public IEnumType? Named(string name)
    {
        var found = facts.Member(name);
        if(found is PropertyResult property)
        {
            return facts.Flags(facts.Closed(found, property.Declared.Type));
        }

        if(found is FieldResult stored)
        {
            return facts.Flags(facts.Closed(found, stored.Declared.Type));
        }

        return null;
    }

    public IReadOnlyList<IEnumType?> Positional(IReadOnlyList<AttributeArgument> arguments)
    {
        var targets = new List<IEnumType?>(arguments.Count);
        var signatures = new List<IReadOnlyList<IMistType>>();
        if(HasLiteral(arguments))
        {
            signatures = Signatures(arguments.Count);
            foreach(var slots in signatures)
            {
                if(Takes(slots, arguments, false))
                {
                    signatures = new List<IReadOnlyList<IMistType>>();
                    break;
                }
            }
        }

        var taking = new List<IReadOnlyList<IMistType>>();
        foreach(var slots in signatures)
        {
            if(Takes(slots, arguments, true))
            {
                taking.Add(slots);
            }
        }

        if(taking.Count == 0)
        {
            taking = signatures;
        }

        for(var i = 0; i < arguments.Count; i++)
        {
            if(arguments[i].Literal is not null)
            {
                targets.Add(Shared(taking, i));
            }
            else
            {
                targets.Add(null);
            }
        }

        return targets;
    }

    public void Select(IReadOnlyList<IFailureValue> arguments, IAttributeRanking ranking)
    {
        if(facts.IsFailed)
        {
            return;
        }

        foreach(var argument in arguments)
        {
            if(failures.IsReported(argument))
            {
                return;
            }
        }

        var accessible = Accessible();
        if(accessible.Count == 0 && arguments.Count == 0)
        {
            return;
        }

        var matching = new List<IConstructor>();
        foreach(var candidate in accessible)
        {
            if(facts.Signature(candidate).Accepts(arguments.Count))
            {
                matching.Add(candidate);
            }
        }

        if(!ranking.Select(matching))
        {
            ranking.Refuse(accessible);
        }
    }

    public bool Reaches(IFailureValue argument, IMistType slot)
    {
        var constant = facts.Constant(argument);
        var written = constant.Type;
        if(ResultRecognition.ShapeOf(written, reading) is ResultShape result)
        {
            written = result.Success;
        }

        var from = facts.Underlying(written);
        var to = facts.Underlying(slot);
        return (facts.Converts(from, to) && !(from is IEnumType && facts.IsNumeric(to)))
            || facts.ConstantFits(constant, from, to)
            || (to is IEnumType && facts.IsNumeric(from) && IsZero(constant));
    }

    private static bool HasLiteral(IReadOnlyList<AttributeArgument> arguments)
    {
        foreach(var argument in arguments)
        {
            if(argument.Literal is not null)
            {
                return true;
            }
        }

        return false;
    }

    private List<IConstructor> Accessible()
    {
        var accessible = new List<IConstructor>();
        foreach(var candidate in facts.Constructors())
        {
            if(IsAccessible(candidate))
            {
                accessible.Add(candidate);
            }
        }

        return accessible;
    }

    private bool IsAccessible(IConstructor candidate)
    {
        if(reading.DeclaringTypeOf(candidate) is IMistType declaring)
        {
            return facts.Admits(candidate, declaring) && !facts.RefusesCreation(candidate, declaring);
        }

        return true;
    }

    private List<IReadOnlyList<IMistType>> Signatures(int count)
    {
        var signatures = new List<IReadOnlyList<IMistType>>();
        foreach(var candidate in Accessible())
        {
            var signature = facts.Signature(candidate);
            if(signature.Accepts(count))
            {
                if(count == signature.ParameterCount || !signature.HasFlattened)
                {
                    signatures.Add(Slots(signature, count, false));
                }

                if(signature.HasFlattened)
                {
                    signatures.Add(Slots(signature, count, true));
                }
            }
        }

        return signatures;
    }

    private static List<IMistType> Slots(IAttributeSignature signature, int count, bool expanded)
    {
        var slots = new List<IMistType>(count);
        for(var i = 0; i < count; i++)
        {
            if(expanded && signature.Element(count, i) is IMistType element)
            {
                slots.Add(element);
            }
            else
            {
                slots.Add(signature.Whole(count, i));
            }
        }

        return slots;
    }

    private bool Takes(IReadOnlyList<IMistType> slots, IReadOnlyList<AttributeArgument> arguments, bool admitsFlags)
    {
        for(var i = 0; i < arguments.Count; i++)
        {
            if(!Fits(arguments[i], slots[i], admitsFlags))
            {
                return false;
            }
        }

        return true;
    }

    private bool Fits(AttributeArgument argument, IMistType slot, bool admitsFlags)
    {
        if(argument.Literal is ExpressionNode literal)
        {
            return FitsAsArray(literal, slot) || (admitsFlags && FitsAsFlags(literal, slot));
        }

        return argument.Value is IFailureValue bound && (failures.IsReported(bound) || Reaches(bound, slot));
    }

    private bool FitsAsArray(ExpressionNode literal, IMistType slot)
    {
        IMistType? target = null;
        if(facts.Literal(literal) is ArrayLiteralExpressionPrimaryNode written && written.Elements is null)
        {
            if(facts.TakesFlagsLiteral(slot))
            {
                return false;
            }

            target = slot;
        }

        return facts.Trial(literal, target) is IFailureValue bound && facts.Implicit(bound.Type, slot);
    }

    private bool FitsAsFlags(ExpressionNode literal, IMistType slot)
    {
        return facts.Flags(slot) is IEnumType flags
            && facts.Trial(literal, flags) is IFailureValue bound
            && !facts.HoldsForeignElement(bound);
    }

    private bool IsZero(IFailureValue value)
    {
        if(facts.IsZeroLiteral(value) is bool zero)
        {
            return zero;
        }

        if(facts.Negated(value) is IFailureValue operand)
        {
            return IsZero(operand);
        }

        return facts.FoldsToZero(value);
    }

    private IEnumType? Shared(List<IReadOnlyList<IMistType>> signatures, int index)
    {
        IEnumType? shared = null;
        var agrees = true;
        foreach(var slots in signatures)
        {
            if(facts.TakesLiteral(slots[index]))
            {
                if(facts.Flags(slots[index]) is IEnumType flags)
                {
                    if(shared is IEnumType first)
                    {
                        agrees = agrees && ReferenceEquals(first, flags);
                    }
                    else
                    {
                        shared = flags;
                    }
                }
                else
                {
                    agrees = false;
                }
            }
        }

        return agrees ? shared : null;
    }
}