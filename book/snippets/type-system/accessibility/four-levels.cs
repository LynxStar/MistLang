using global::Standard;

namespace Snippet;

public class Account
{
    public string name;
    private int balance;
    protected int overdraftLimit;
    internal string accountType;

    public Account(string name, int balance, int overdraftLimit, string accountType)
    {
        this.name = "";
        this.balance = default(int);
        this.overdraftLimit = default(int);
        this.accountType = "";
        this.name = name;
        this.balance = balance;
        this.overdraftLimit = overdraftLimit;
        this.accountType = accountType;
    }

    public int GetBalance()
    {
        return this.balance;
    }
}
