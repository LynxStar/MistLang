using global::Standard;

namespace Snippet;

public class AppConfig
{
    private string appName;
    private string version;

    public AppConfig(string appName, string version)
    {
        this.appName = "";
        this.version = "";
        this.appName = appName;
        this.version = version;
    }

    public string Display()
    {
        return $"App: {this.appName} v{this.version}";
    }
}
