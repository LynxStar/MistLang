using global::Standard;

namespace Snippet;

public class Robot : global::Snippet.IFullyDescribable
{
    private string model;
    private int version;

    public Robot(string model, int version)
    {
        this.model = "";
        this.version = default(int);
        this.model = model;
        this.version = version;
    }

    public string Describe()
    {
        return global::System.FormattableString.Invariant($"Robot: {this.model} v{this.version}");
    }

    public string DetailedDescribe()
    {
        return global::System.FormattableString.Invariant($"Robot model {this.model}, version {this.version}, fully operational");
    }
}
