#nullable enable annotations
using Console = System.Console;
namespace Snippets;
public class Program
{
    public static void Main()
    {
        Resource r = new Resource("db-conn");
        try
        {
            Resource t1 = MistContext.slot0.Value;
            MistContext.slot0.Value = r;
            try
            {
                Console.WriteLine(("using " + r.Name));
            }
            finally
            {
                MistContext.slot0.Value = t1;
            }
        }
        finally
        {
            r.Drop();
        }
    }
}

#nullable enable annotations
using Console = System.Console;
namespace Snippets;
public class Resource
{
    public string Name;
    public Resource(string name)
    {
        this.Name = name;
    }
    public void Drop()
    {
        Console.WriteLine((("Resource(" + this.Name) + ").Drop()"));
    }
}
