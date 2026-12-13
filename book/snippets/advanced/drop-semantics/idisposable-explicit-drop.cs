using global::Standard;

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
        global::System.Console.WriteLine($"Resource({this.Name}).Drop()");
    }
}

public class Program
{
    public static void Main()
    {
        {
            var r = new global::Snippets.Resource("db-conn");
            global::MistContext.Push<global::Snippets.Resource>(r);
            try
            {
                global::System.Console.WriteLine($"using {r.Name}");
            }
            finally
            {
                global::MistContext.Pop<global::Snippets.Resource>();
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
