#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Account
{
    private int balance;
    public Account(int initial)
    {
        this.balance = initial;
    }
    private int ApplyFee(int amount)
    {
        return (amount - 1);
    }
    public void Deposit(int amount)
    {
        int t4 = (this.balance + this.ApplyFee(amount));
        this.balance = t4;
    }
    public int GetBalance()
    {
        return this.balance;
    }
    public static void Main(string[] args)
    {
        Account acct = new Account(100);
        acct.Deposit(50);
        Console.WriteLine(("Balance: " + MistText.Format(acct.GetBalance())));
    }
}
