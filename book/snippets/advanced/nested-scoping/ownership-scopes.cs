using Standard;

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
        return System.FormattableString.Invariant($"Resource({this.Id})");
    }

    public void Update(int id)
    {
        this.Id = id;
    }
}

public class OwnershipScopeDemo
{
    public static void ReadOnly(Resource r)
    {
        System.Console.WriteLine($"frozen view: {r.Describe()}");
    }

    public static void Main(string[] args)
    {
        Resource res = new Resource(1);
        {
            Resource view = res;
            ReadOnly(view);
        }
        res.Update(2);
        System.Console.WriteLine($"after update: {res.Describe()}");
    }

    public OwnershipScopeDemo()
    {
    }

    public static OwnershipScopeDemo __CreateDefault()
    {
        return new OwnershipScopeDemo();
    }
}
