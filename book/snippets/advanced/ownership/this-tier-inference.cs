using global::Standard;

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
        return global::System.FormattableString.Invariant($"Account({this.Name}, balance={this.Balance})");
    }
}

public class ThisTierInferenceDemo
{
    public static void Report(global::Snippet.Account a)
    {
        global::System.Console.WriteLine($"frozen summary={a.Summary()}");
    }

    public static void Main()
    {
        global::Snippet.Account acct = new global::Snippet.Account("Alice", 100);
        global::System.Console.WriteLine($"summary={acct.Summary()}");
        acct.Deposit(50);
        global::System.Console.WriteLine($"after deposit={acct.Summary()}");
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
