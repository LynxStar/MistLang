using global::Standard;

namespace Snippet;

[global::System.Runtime.InteropServices.StructLayout(global::System.Runtime.InteropServices.LayoutKind.Sequential)]
public struct Locale
{
    public string Language;

    public Locale(string language)
    {
        this.Language = "";
        this.Language = language;
    }

    private Locale(string p0, global::Mist.Emission.CSharp.__StructInit marker)
    {
        this.Language = p0;
    }

    internal static Locale __FromParts(string p0, global::Mist.Emission.CSharp.__StructInit marker)
    {
        return new Locale(p0, default(global::Mist.Emission.CSharp.__StructInit));
    }
}

public class Consumers
{
    public static string GetLocale()
    {
        var loc = (global::Snippet.Locale)global::MistContext.Peek<global::Snippet.Locale>();
        return loc.Language;
    }

    public Consumers()
    {
    }

    public static Consumers __CreateDefault()
    {
        return new Consumers();
    }
}

public class Program
{
    public static void Main(string[] args)
    {
        {
            var __e1 = new global::Snippet.Locale("en-US");
            global::MistContext.Push<global::Snippet.Locale>(__e1);
            try
            {
                string result = global::Snippet.Consumers.GetLocale();
                global::System.Console.WriteLine(result);
            }
            finally
            {
                global::MistContext.Pop<global::Snippet.Locale>();
            }
        }
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
