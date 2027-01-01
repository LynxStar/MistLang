#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class ThisTierInferenceDemo
{
    public static void Report(Account a)
    {
        Console.WriteLine(("frozen summary=" + a.Summary()));
    }
    public static void Main()
    {
        Account acct = new Account("Alice", 100);
        Console.WriteLine(("summary=" + acct.Summary()));
        acct.Deposit(50);
        Console.WriteLine(("after deposit=" + acct.Summary()));
        ThisTierInferenceDemo.Report(acct);
    }
}

#nullable enable annotations
namespace Snippet;
public class Account
{
    public string Name;
    public int Balance;
    public Account(string name, int balance)
    {
        this.Name = name;
        this.Balance = balance;
    }
    public void Deposit(int amount)
    {
        int t3 = (this.Balance + amount);
        this.Balance = t3;
    }
    public string Summary()
    {
        string t1 = this.Name;
        string t3 = MistText.Format(this.Balance);
        return (((("Account(" + t1) + ", balance=") + t3) + ")");
    }
}
