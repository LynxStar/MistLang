#nullable enable annotations
namespace Snippet;
public class Robot : IFullyDescribable
{
    private string model;
    private int version;
    public Robot(string model, int version)
    {
        this.model = model;
        this.version = version;
    }
    public string Describe()
    {
        string t1 = this.model;
        string t3 = MistText.Format(this.version);
        return ((("Robot: " + t1) + " v") + t3);
    }
    public string DetailedDescribe()
    {
        string t1 = this.model;
        string t3 = MistText.Format(this.version);
        return (((("Robot model " + t1) + ", version ") + t3) + ", fully operational");
    }
}
