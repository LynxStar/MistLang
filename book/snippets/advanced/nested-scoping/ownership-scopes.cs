using global::Standard;

namespace Snippet;

public class Resource
{
    public int Id;

    public Resource(int id)
    {
        this.Id = default(int);
        this.Id = id;
    }

    public string Describe()
    {
        return global::System.FormattableString.Invariant($"Resource({this.Id})");
    }

    public void Update(int id)
    {
        this.Id = id;
    }
}

public class OwnershipScopeDemo
{
    public static void ReadOnly(global::Snippet.Resource r)
    {
        global::System.Console.WriteLine($"frozen view: {r.Describe()}");
    }

    public static void Main(string[] args)
    {
        global::Snippet.Resource res = new global::Snippet.Resource(1);
        {
            global::Snippet.Resource view = res;
            ReadOnly(view);
        }
        res.Update(2);
        global::System.Console.WriteLine($"after update: {res.Describe()}");
    }

    public OwnershipScopeDemo()
    {
    }

    public static OwnershipScopeDemo __CreateDefault()
    {
        return new OwnershipScopeDemo();
    }
}
