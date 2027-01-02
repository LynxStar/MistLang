namespace Mist.Common.Diagnostics;

internal static class RegistryVocabulary
{
    public static bool IsNumber(string? number)
    {
        if(number is { } text)
        {
            if(text.Length != 8 || text[0] != 'M' || text[1] != 'I' || text[2] != 'S' || text[3] != 'T')
            {
                return false;
            }

            var isZero = true;
            for(var position = 4; position < text.Length; position++)
            {
                var digit = text[position];
                if(digit is < '0' or > '9')
                {
                    return false;
                }

                isZero = isZero && digit == '0';
            }

            return !isZero;
        }

        return false;
    }

    public static bool IsCategory(string category)
    {
        return category is "Syn" or "Nam" or "Typ" or "Dec" or "Flw" or "Own" or "Eff" or "Interop" or "Bck" or "Cfg"
            or "Dep" or "Iox" or "Ice";
    }

    public static bool IsPolicy(string policy)
    {
        return policy is "Fixed" or "Promotable" or "Optional";
    }

    public static bool IsSameCategory(string category, string wanted)
    {
        return category == wanted;
    }
}