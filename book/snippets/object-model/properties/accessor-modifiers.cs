#nullable enable annotations
namespace Snippet;
public class Account
{
    internal string __storage_Name;
    internal int __storage_Balance = Snippet.Account.Initialize_Balance();
    public Account(string name)
    {
        this.__storage_Name = name;
    }
    public void Deposit(int amount)
    {
        int t3 = (this.__storage_Balance + amount);
        this.__storage_Balance = t3;
    }
    internal static int Initialize_Balance()
    {
        return 0;
    }
    public string Name
    {
        get
        {
            return this.__storage_Name;
        }
        private set
        {
            this.__storage_Name = value;
        }
    }
    public int Balance
    {
        get
        {
            return this.__storage_Balance;
        }
        private set
        {
            this.__storage_Balance = value;
        }
    }
}
