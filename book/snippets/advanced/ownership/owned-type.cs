using global::Standard;

namespace Snippet;

public class UniqueHandle
{
    private int Id;
    private int RefCount;

    public UniqueHandle(int id)
    {
        this.Id = default(int);
        this.RefCount = default(int);
        this.Id = id;
        this.RefCount = 1;
    }

    public int GetId()
    {
        return this.Id;
    }

    public void Touch()
    {
        this.RefCount = this.RefCount + 1;
    }

    public string Describe()
    {
        return global::System.FormattableString.Invariant($"UniqueHandle(Id={this.Id}, RefCount={this.RefCount})");
    }
}

public class OwnedTypeDemo
{
    public static void Run()
    {
        global::Snippet.UniqueHandle h = new global::Snippet.UniqueHandle(42);
        h.Touch();
        global::System.Console.WriteLine($"handle={h.Describe()}");
    }

    public OwnedTypeDemo()
    {
    }

    public static OwnedTypeDemo __CreateDefault()
    {
        return new OwnedTypeDemo();
    }
}
