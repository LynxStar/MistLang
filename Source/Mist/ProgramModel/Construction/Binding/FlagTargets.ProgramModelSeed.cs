using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal interface IFlagTypeFacts
{
    IMistType Normalize(IMistType entity);
    bool IsUnresolved(IMistType entity);
    bool Converts(IMistType source, IMistType target);
    bool AnyImplicitParameter(IMistType owner, Func<IMistType, bool> accepts);
}

internal static class FlagTargets
{
    private static IMistType Plain(IMistType entity, IFlagTypeFacts facts)
    {
        var normalized = facts.Normalize(entity);
        if(normalized is IRefinedType refined)
        {
            return Plain(refined.BaseType, facts);
        }

        return normalized;
    }

    public static IEnumType? Enum(IMistType entity, IFlagTypeFacts facts)
    {
        if(Plain(entity, facts) is IEnumType candidate && candidate.IsFlags)
        {
            return candidate;
        }

        return null;
    }

    public static IEnumType? Of(IMistType? expected, Func<IMistType, IMistType> arrayOf, IFlagTypeFacts facts)
    {
        if(expected is IMistType entity)
        {
            if(Enum(entity, facts) is IEnumType direct)
            {
                return direct;
            }

            if(Plain(entity, facts) is IUnionType union)
            {
                IEnumType? found = null;
                var count = 0;
                foreach(var part in union.Constituents)
                {
                    if(Enum(part, facts) is IEnumType candidate)
                    {
                        found = candidate;
                        count++;
                    }
                }

                if(count == 1 && found is IEnumType only)
                {
                    foreach(var part in union.Constituents)
                    {
                        if(TakesArray(part, only, arrayOf, facts, true))
                        {
                            return null;
                        }
                    }

                    return only;
                }
            }
        }

        return null;
    }

    public static bool TakesLiteral(IMistType entity, IMistType unknownType, Func<IMistType, IMistType> arrayOf, IFlagTypeFacts facts)
    {
        return Enum(entity, facts) is not null || TakesArray(entity, unknownType, arrayOf, facts, true);
    }

    private static bool TakesArray(IMistType entity, IMistType written, Func<IMistType, IMistType> arrayOf, IFlagTypeFacts facts, bool operators)
    {
        var plain = Plain(entity, facts);
        if(plain is IEnumType)
        {
            return false;
        }

        if(plain is ITypeParameter || facts.IsUnresolved(plain))
        {
            return true;
        }

        if(plain is IConstructedType constructed)
        {
            foreach(var element in constructed.TypeArguments)
            {
                if(facts.Converts(arrayOf(element), plain))
                {
                    return true;
                }
            }
        }

        return facts.Converts(arrayOf(written), plain)
            || (operators && facts.AnyImplicitParameter(plain, parameter => TakesArray(parameter, written, arrayOf, facts, false)));
    }
}