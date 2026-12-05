using Standard;

namespace Snippet;

public class Account
{
    public string Name;
    public int Balance;

    public Account(string name, int balance)
    {
        this.Name = "";
        this.Balance = default(int);
        this.Name = name;
        this.Balance = balance;
    }

    public void Deposit(int amount)
    {
        this.Balance = this.Balance + amount;
    }

    public string Summary()
    {
        return System.FormattableString.Invariant($"Account({this.Name}, balance={this.Balance})");
    }
}

public class ThisTierInferenceDemo
{
    public static void Report(Snippet.Account a)
    {
        System.Console.WriteLine($"frozen summary={a.Summary()}");
    }

    public static void Main()
    {
        Snippet.Account acct = new Snippet.Account("Alice", 100);
        System.Console.WriteLine($"summary={acct.Summary()}");
        acct.Deposit(50);
        System.Console.WriteLine($"after deposit={acct.Summary()}");
        Report(acct);
    }

    public ThisTierInferenceDemo()
    {
    }

    public static ThisTierInferenceDemo __CreateDefault()
    {
        return new ThisTierInferenceDemo();
    }
}
