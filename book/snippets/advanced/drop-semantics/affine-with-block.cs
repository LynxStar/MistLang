#nullable enable annotations
using Console = System.Console;
namespace Snippets;
public class Program
{
    public static void Main()
    {
        {
            Transaction installed = new Transaction("tx-001");
            try
            {
                Transaction t1 = MistContext.slot0.Value;
                MistContext.slot0.Value = installed;
                try
                {
                    Console.WriteLine("Inside transaction");
                }
                finally
                {
                    MistContext.slot0.Value = t1;
                }
            }
            finally
            {
                installed.Drop();
            }
        }
        Transaction token = new Transaction("tx-002");
        Console.WriteLine((("Created " + token.GetId()) + ", not dropping"));
    }
}

#nullable enable annotations
using Console = System.Console;
namespace Snippets;
public class Transaction
{
    private string Id;
    public Transaction(string id)
    {
        this.Id = id;
    }
    public void Drop()
    {
        Console.WriteLine((("Transaction(" + this.Id) + ") committed"));
    }
    public string GetId()
    {
        return this.Id;
    }
}
