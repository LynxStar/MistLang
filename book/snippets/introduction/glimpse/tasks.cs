using Standard;

namespace Reviews;

public class Draft
{
    public string Title;

    public Draft(string title)
    {
        this.Title = "";
        this.Title = title;
    }

    public void Drop()
    {
        System.Console.WriteLine($"Closed {this.Title}");
    }
}

public class Program
{
    public static async System.Threading.Tasks.Task Review(Draft draft, string name)
    {
        System.Console.WriteLine($"{name} read {draft.Title}");
    }

    public static async System.Threading.Tasks.Task SendForReview()
    {
        Draft draft = new Draft("A glimpse of Mist");
        try
        {
            var __e1 = Review(draft, "Ada");
            try
            {
                var __e2 = Review(draft, "Lin");
                try
                {
                }
                finally
                {
                    await __e2;
                }
            }
            finally
            {
                await __e1;
            }
        }
        finally
        {
            draft.Drop();
        }
    }

    public static async System.Threading.Tasks.Task Main()
    {
        await SendForReview();
        System.Console.WriteLine("Done");
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
