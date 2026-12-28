#nullable enable annotations
namespace Snippet;
public class InferenceDemo
{
    public static int Identity(int value)
    {
        return value;
    }
    public static string Unwrap(Container_Of_String container)
    {
        return container.GetValue();
    }
    public static void Run()
    {
        int x = InferenceDemo.Identity(42);
        int y = InferenceDemo.Identity(42);
        Container_Of_String box = new Container_Of_String("hello");
        string s = InferenceDemo.Unwrap(box);
    }
}

#nullable enable annotations
namespace Snippet;
public class Container_Of_String
{
    private string value;
    public Container_Of_String(string value)
    {
        this.value = value;
    }
    public string GetValue()
    {
        return this.value;
    }
}
