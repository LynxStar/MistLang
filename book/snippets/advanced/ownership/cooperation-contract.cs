using Standard;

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
        return System.FormattableString.Invariant($"Payload({this.Size})");
    }
}

public class Envelope
{
    private Payload Body;
    private int Stamp;

    public Envelope(Payload body)
    {
        this.Stamp = default(int);
        this.Body = body;
        this.Stamp = 1;
    }

    public void Reseal()
    {
        this.Body = new Payload(0);
        this.Stamp = this.Stamp + 1;
    }

    public string Describe()
    {
        return System.FormattableString.Invariant($"Envelope(Body={this.Body.Describe()}, Stamp={this.Stamp})");
    }
}

public class CooperationContractDemo
{
    public static void Main()
    {
        Payload body = new Payload(256);
        Envelope e = new Envelope(body);
        e.Reseal();
        System.Console.WriteLine($"contract={e.Describe()}");
    }

    public CooperationContractDemo()
    {
    }

    public static CooperationContractDemo __CreateDefault()
    {
        return new CooperationContractDemo();
    }
}
