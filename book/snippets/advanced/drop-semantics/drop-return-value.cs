#nullable enable annotations
using Console = System.Console;
namespace Snippets;
public class Program
{
    public static void Main()
    {
        SecretBox box = new SecretBox("password123");
        string secret = box.Drop();
        Console.WriteLine(("Got: " + secret));
    }
}

#nullable enable annotations
using Console = System.Console;
namespace Snippets;
public class SecretBox
{
    private string Secret;
    public SecretBox(string secret)
    {
        this.Secret = secret;
    }
    public string Drop()
    {
        Console.WriteLine("SecretBox consumed");
        return this.Secret;
    }
}
