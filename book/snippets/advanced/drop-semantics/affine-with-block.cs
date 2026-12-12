using global::Standard;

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
        global::System.Console.WriteLine($"Transaction({this.Id}) committed");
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
            var __e1 = new global::Snippets.Transaction("tx-001");
            global::MistContext.Push<global::Snippets.Transaction>(__e1);
            try
            {
                global::System.Console.WriteLine("Inside transaction");
            }
            finally
            {
                global::MistContext.Pop<global::Snippets.Transaction>();
                __e1.Drop();
            }
        }
        global::Snippets.Transaction token = new global::Snippets.Transaction("tx-002");
        global::System.Console.WriteLine($"Created {token.GetId()}, not dropping");
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
