#nullable enable annotations
using Console = System.Console;
namespace Reviews;
public class Program
{
    public static async System.Threading.Tasks.Task Review(Draft draft, string name)
    {
        string t1 = name;
        string t2 = draft.Title;
        Console.WriteLine(((t1 + " read ") + t2));
    }
    public static async System.Threading.Tasks.Task SendForReview()
    {
        Draft draft = new Draft("A glimpse of Mist");
        try
        {
            Program.Review(draft, "Ada");
            Program.Review(draft, "Lin");
        }
        finally
        {
            draft.Drop();
        }
    }
    public static async System.Threading.Tasks.Task Main()
    {
        await Program.SendForReview();
        Console.WriteLine("Done");
    }
}

#nullable enable annotations
using Console = System.Console;
namespace Reviews;
public class Draft
{
    public string Title;
    public Draft(string title)
    {
        this.Title = title;
    }
    public void Drop()
    {
        Console.WriteLine(("Closed " + this.Title));
    }
}
