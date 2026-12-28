#nullable enable annotations
namespace Snippet;
public class AppConfig
{
    private string appName;
    private string version;
    public AppConfig(string appName, string version)
    {
        this.appName = appName;
        this.version = version;
    }
    public string Display()
    {
        string t1 = this.appName;
        string t2 = this.version;
        return ((("App: " + t1) + " v") + t2);
    }
}
