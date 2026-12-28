namespace Mist.Backends.CSharpTranspiler.AmbientProvider;

internal static class NameFormatTranslator
{
    public static string MistNameToClrName(string mistName, int erasedParameters = 0)
    {
        var angleBracketStart = mistName.IndexOf('<');
        if(angleBracketStart < 0)
        {
            return mistName;
        }

        var baseName = mistName[..angleBracketStart];
        var commas = mistName.Count(c => c == ',');
        return ClrName(baseName, commas + 1 - erasedParameters);
    }

    public static string ClrName(string baseName, int arity)
    {
        return arity == 0 ? baseName : $"{baseName}`{arity}";
    }

    public static string ClrNameToMistName(string clrName)
    {
        var backtickIndex = clrName.IndexOf('`');
        if(backtickIndex < 0)
        {
            return clrName;
        }

        var baseName = clrName[..backtickIndex];
        var arityStr = clrName[(backtickIndex + 1)..];
        if(!int.TryParse(arityStr, out var arity) || arity < 1)
        {
            return clrName;
        }

        var commas = new string(',', arity - 1);
        return $"{baseName}<{commas}>";
    }
}