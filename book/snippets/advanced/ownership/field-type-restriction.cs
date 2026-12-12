using global::Standard;

namespace Snippet;

public class Vault
{
    public string Secret;
    public int AccessCount;

    public Vault(string secret)
    {
        this.Secret = "";
        this.AccessCount = default(int);
        this.Secret = secret;
        this.AccessCount = 0;
    }

    public void RotateSecret(string newSecret)
    {
        this.Secret = newSecret;
        this.AccessCount = this.AccessCount + 1;
    }

    public string Describe()
    {
        return global::System.FormattableString.Invariant($"Vault(accesses={this.AccessCount}, secret={this.Secret})");
    }
}

public class FieldTypeRestrictionDemo
{
    public static void Main()
    {
        global::Snippet.Vault vault = new global::Snippet.Vault("top-secret");
        global::System.Console.WriteLine($"initial={vault.Describe()}");
        vault.RotateSecret("new-secret");
        global::System.Console.WriteLine($"rotated={vault.Describe()}");
    }

    public FieldTypeRestrictionDemo()
    {
    }

    public static FieldTypeRestrictionDemo __CreateDefault()
    {
        return new FieldTypeRestrictionDemo();
    }
}
