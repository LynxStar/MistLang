using Standard;

namespace Snippets;

public class Resource
{
    public string Name;

    public Resource(string name)
    {
        this.Name = "";
        this.Name = name;
    }

    public void Drop()
    {
        System.Console.WriteLine($"Resource({this.Name}).Drop()");
    }
}

public class Program
{
    public static void Main()
    {
        {
            var r = new Resource("db-conn");
            MistContext.Push<Resource>(r);
            try
            {
                System.Console.WriteLine($"using {r.Name}");
            }
            finally
            {
                MistContext.Pop<Resource>();
                r.Drop();
            }
        }
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
