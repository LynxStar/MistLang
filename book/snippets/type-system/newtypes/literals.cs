#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    private static string Describe(UserId id)
    {
        return ("user " + MistText.Format(((int)id)));
    }
    public static void Main(string[] args)
    {
        UserId id = ((UserId)7);
        UserId t1 = ((UserId)8);
        id = t1;
        UserId[] t2 = new UserId[2];
        UserId t3 = ((UserId)10);
        t2[0] = t3;
        UserId t4 = ((UserId)11);
        t2[1] = t4;
        UserId[] team = t2;
        Account account = new Account();
        string t6 = Program.Describe(id);
        string t10 = MistText.Format(((int)team[0]));
        string t14 = MistText.Format(((int)team[1]));
        Console.WriteLine(((((t6 + " team=") + t10) + ",") + t14));
        string t21 = MistText.Format(((int)account.Owner));
        string t24 = MistText.Format(((int)account.Manager));
        string t27 = MistText.Format(((int)Account.Guest()));
        Console.WriteLine(((((("owner=" + t21) + " manager=") + t24) + " guest=") + t27));
        UserId t33 = ((UserId)9);
        Console.WriteLine(Program.Describe(t33));
    }
}

#nullable enable annotations
namespace Snippet;
public class Account
{
    public UserId Owner = Account.Initialize_Owner();
    public UserId Manager { get; set; } = Account.Initialize_Manager();
    public static UserId Guest()
    {
        UserId t1 = ((UserId)0);
        return t1;
    }
    internal static UserId Initialize_Owner()
    {
        UserId t1 = ((UserId)1);
        return t1;
    }
    internal static UserId Initialize_Manager()
    {
        UserId t1 = ((UserId)2);
        return t1;
    }
}
