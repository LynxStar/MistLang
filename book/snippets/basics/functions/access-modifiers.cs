using global::Standard;

namespace Snippet;

public class Account
{
    private int balance;

    public Account(int initial)
    {
        this.balance = default(int);
        this.balance = initial;
    }

    private int ApplyFee(int amount)
    {
        return amount - 1;
    }

    public void Deposit(int amount)
    {
        this.balance = this.balance + ApplyFee(amount);
    }

    public int GetBalance()
    {
        return this.balance;
    }

    public static void Main(string[] args)
    {
        global::Snippet.Account acct = new global::Snippet.Account(100);
        acct.Deposit(50);
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"Balance: {acct.GetBalance()}"));
    }
}
