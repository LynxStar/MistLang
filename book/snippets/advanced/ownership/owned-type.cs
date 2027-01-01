#nullable enable annotations
namespace Snippet;
public class UniqueHandle
{
    private int Id;
    private int RefCount;
    public UniqueHandle(int id)
    {
        this.Id = id;
        this.RefCount = 1;
    }
    public int GetId()
    {
        return this.Id;
    }
    public void Touch()
    {
        int t2 = (this.RefCount + 1);
        this.RefCount = t2;
    }
    public string Describe()
    {
        string t2 = MistText.Format(this.Id);
        string t4 = MistText.Format(this.RefCount);
        return (((("UniqueHandle(Id=" + t2) + ", RefCount=") + t4) + ")");
    }
}

#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class OwnedTypeDemo
{
    public static void Run()
    {
        UniqueHandle h = new UniqueHandle(42);
        h.Touch();
        Console.WriteLine(("handle=" + h.Describe()));
    }
}
