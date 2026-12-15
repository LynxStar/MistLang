using Standard;

namespace Snippet;

public class Account
{
    public UserId Owner = ((UserId)(1));

    public UserId Manager { get; set; } = ((UserId)(2));

    public static UserId Guest()
    {
        return ((UserId)(0));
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
    private static string Describe(UserId id)
    {
        return $"user {id}";
    }

    public static void Main(string[] args)
    {
        UserId id = ((UserId)(7));
        id = ((UserId)(8));
        UserId[] team = new UserId[] { ((UserId)(10)), ((UserId)(11)) };
        Account account = new Account();
        System.Console.WriteLine($"{Describe(id)} team={team[0]},{team[1]}");
        System.Console.WriteLine($"owner={account.Owner} manager={account.Manager} guest={Account.Guest()}");
        System.Console.WriteLine(Describe(((UserId)(9))));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
