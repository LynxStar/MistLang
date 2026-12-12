using global::Standard;

namespace Snippet;

public class Account
{
    public global::Snippet.UserId Owner = ((global::Snippet.UserId)(1));

    public global::Snippet.UserId Manager { get; set; } = ((global::Snippet.UserId)(2));

    public static global::Snippet.UserId Guest()
    {
        return ((global::Snippet.UserId)(0));
    }

    public Account()
    {
    }

    public static Account __CreateDefault()
    {
        return new Account();
    }
}

public class Program
{
    private static string Describe(global::Snippet.UserId id)
    {
        return $"user {id}";
    }

    public static void Main(string[] args)
    {
        global::Snippet.UserId id = ((global::Snippet.UserId)(7));
        id = ((global::Snippet.UserId)(8));
        global::Snippet.UserId[] team = new global::Snippet.UserId[] { ((global::Snippet.UserId)(10)), ((global::Snippet.UserId)(11)) };
        global::Snippet.Account account = new global::Snippet.Account();
        global::System.Console.WriteLine($"{Describe(id)} team={team[0]},{team[1]}");
        global::System.Console.WriteLine($"owner={account.Owner} manager={account.Manager} guest={(global::Snippet.Account.Guest())}");
        global::System.Console.WriteLine(Describe(((global::Snippet.UserId)(9))));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
