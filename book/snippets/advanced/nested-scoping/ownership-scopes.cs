#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class OwnershipScopeDemo
{
    public static void ReadOnly(Resource r)
    {
        Console.WriteLine(("frozen view: " + r.Describe()));
    }
    public static void Main(string[] args)
    {
        Resource res = new Resource(1);
        {
            Resource view = res;
            OwnershipScopeDemo.ReadOnly(view);
        }
        res.Update(2);
        Console.WriteLine(("after update: " + res.Describe()));
    }
}

#nullable enable annotations
namespace Snippet;
public class Resource
{
    public int Id;
    public Resource(int id)
    {
        this.Id = id;
    }
    public string Describe()
    {
        return (("Resource(" + MistText.Format(this.Id)) + ")");
    }
    public void Update(int id)
    {
        this.Id = id;
    }
}
