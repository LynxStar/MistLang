using MyProject.Models;
using MyProject.Services;
using Standard;

namespace MyProject;

internal class Program
{
    public static void Main()
    {
        User user = new User("Alice");
        UserService service = new UserService();
        System.Console.WriteLine(service.Greet(user));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
