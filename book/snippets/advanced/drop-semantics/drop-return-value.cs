using global::Standard;

namespace Snippets;

public class SecretBox
{
    private string Secret;

    public SecretBox(string secret)
    {
        this.Secret = "";
        this.Secret = secret;
    }

    public string Drop()
    {
        global::System.Console.WriteLine("SecretBox consumed");
        return this.Secret;
    }
}

public class Program
{
    public static void Main()
    {
        global::Snippets.SecretBox box = new global::Snippets.SecretBox("password123");
        string secret = box.Drop();
        global::System.Console.WriteLine($"Got: {secret}");
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
