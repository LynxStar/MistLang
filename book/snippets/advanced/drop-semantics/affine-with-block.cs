using Standard;

namespace Snippets;

public class Transaction
{
    private string Id;

    public Transaction(string id)
    {
        this.Id = "";
        this.Id = id;
    }

    public void Drop()
    {
        System.Console.WriteLine($"Transaction({this.Id}) committed");
    }

    public string GetId()
    {
        return this.Id;
    }
}

public class Program
{
    public static void Main()
    {
        {
            var __e1 = new Transaction("tx-001");
            MistContext.Push<Transaction>(__e1);
            try
            {
                System.Console.WriteLine("Inside transaction");
            }
            finally
            {
                MistContext.Pop<Transaction>();
                __e1.Drop();
            }
        }
        Transaction token = new Transaction("tx-002");
        System.Console.WriteLine($"Created {token.GetId()}, not dropping");
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
