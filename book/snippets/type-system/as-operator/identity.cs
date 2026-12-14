using global::Standard;

namespace Snippet;

public class Dog
{
    public string Name;

    public Dog(string name)
    {
        this.Name = "";
        this.Name = name;
    }
}

public class Program
{
    public static void Main(string[] args)
    {
        global::Snippet.Dog dog = new global::Snippet.Dog("Rex");
        global::Snippet.Dog same = dog;
        global::System.Console.WriteLine(same.Name);
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
