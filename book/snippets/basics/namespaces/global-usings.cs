#nullable enable annotations
using Console = System.Console;
namespace MyProject;
internal class Program
{
    public static void Main()
    {
        Models.User user = new Models.User("Alice");
        Services.UserService service = new Services.UserService();
        Console.WriteLine(service.Greet(user));
    }
}
