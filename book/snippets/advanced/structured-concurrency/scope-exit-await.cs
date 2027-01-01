#nullable enable annotations
using Console = System.Console;
public static class __MistEntry
{
    public static int Main(string[] args)
    {
        async System.Threading.Tasks.Task<string> FetchData()
        {
            return "data";
        }
        async System.Threading.Tasks.Task SendNotification()
        {
            Console.WriteLine("Notification sent");
        }
        async System.Threading.Tasks.Task ProcessAll()
        {
            FetchData();
            SendNotification();
            Console.WriteLine("Processing...");
        }
        return 0;
    }
}
