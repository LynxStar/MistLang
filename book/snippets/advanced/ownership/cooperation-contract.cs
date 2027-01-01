#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class CooperationContractDemo
{
    public static void Main()
    {
        Payload body = new Payload(256);
        Envelope e = new Envelope(body);
        e.Reseal();
        Console.WriteLine(("contract=" + e.Describe()));
    }
}

#nullable enable annotations
namespace Snippet;
public class Payload
{
    public int Size;
    public Payload(int size)
    {
        this.Size = size;
    }
    public string Describe()
    {
        return (("Payload(" + MistText.Format(this.Size)) + ")");
    }
}

#nullable enable annotations
namespace Snippet;
public class Envelope
{
    private Payload Body;
    private int Stamp;
    public Envelope(Payload body)
    {
        this.Body = body;
        this.Stamp = 1;
    }
    public void Reseal()
    {
        Payload t1 = new Payload(0);
        this.Body = t1;
        int t3 = (this.Stamp + 1);
        this.Stamp = t3;
    }
    public string Describe()
    {
        string t2 = this.Body.Describe();
        string t4 = MistText.Format(this.Stamp);
        return (((("Envelope(Body=" + t2) + ", Stamp=") + t4) + ")");
    }
}
