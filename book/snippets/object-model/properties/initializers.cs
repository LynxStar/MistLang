#nullable enable annotations
namespace Snippet;
public class Config
{
    public int Timeout { get; set; } = Config.Initialize_Timeout();
    public bool Verbose { get; set; } = Config.Initialize_Verbose();
    public string Name { get; set; } = Config.Initialize_Name();
    internal static int Initialize_Timeout()
    {
        return 30;
    }
    internal static bool Initialize_Verbose()
    {
        return false;
    }
    internal static string Initialize_Name()
    {
        return "default";
    }
}
