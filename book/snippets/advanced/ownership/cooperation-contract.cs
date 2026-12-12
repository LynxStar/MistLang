using global::Standard;

namespace Snippet;

public class Payload
{
    public int Size;

    public Payload(int size)
    {
        this.Size = default(int);
        this.Size = size;
    }

    public string Describe()
    {
        return global::System.FormattableString.Invariant($"Payload({this.Size})");
    }
}

public class Envelope
{
    private global::Snippet.Payload Body;
    private int Stamp;

    public Envelope(global::Snippet.Payload body)
    {
        this.Stamp = default(int);
        this.Body = body;
        this.Stamp = 1;
    }

    public void Reseal()
    {
        this.Body = new global::Snippet.Payload(0);
        this.Stamp = this.Stamp + 1;
    }

    public string Describe()
    {
        return global::System.FormattableString.Invariant($"Envelope(Body={this.Body.Describe()}, Stamp={this.Stamp})");
    }
}

public class CooperationContractDemo
{
    public static void Main()
    {
        global::Snippet.Payload body = new global::Snippet.Payload(256);
        global::Snippet.Envelope e = new global::Snippet.Envelope(body);
        e.Reseal();
        global::System.Console.WriteLine($"contract={e.Describe()}");
    }

    public CooperationContractDemo()
    {
    }

    public static CooperationContractDemo __CreateDefault()
    {
        return new CooperationContractDemo();
    }
}
