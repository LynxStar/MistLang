#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class FieldTypeRestrictionDemo
{
    public static void Main()
    {
        Vault vault = new Vault("top-secret");
        Console.WriteLine(("initial=" + vault.Describe()));
        vault.RotateSecret("new-secret");
        Console.WriteLine(("rotated=" + vault.Describe()));
    }
}

#nullable enable annotations
namespace Snippet;
public class Vault
{
    public string Secret;
    public int AccessCount;
    public Vault(string secret)
    {
        this.Secret = secret;
        this.AccessCount = 0;
    }
    public void RotateSecret(string newSecret)
    {
        this.Secret = newSecret;
        int t2 = (this.AccessCount + 1);
        this.AccessCount = t2;
    }
    public string Describe()
    {
        string t2 = MistText.Format(this.AccessCount);
        string t3 = this.Secret;
        return (((("Vault(accesses=" + t2) + ", secret=") + t3) + ")");
    }
}
