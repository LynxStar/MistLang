using global::Standard;

namespace Snippet;

public class FormalCat : global::Snippet.IGreetable
{
    private string catName;

    public FormalCat(string catName)
    {
        this.catName = "";
        this.catName = catName;
    }

    public string Name()
    {
        return this.catName;
    }

    public string Greet()
    {
        return $"Good day. I am {this.Name()}, and I require attention.";
    }
}
