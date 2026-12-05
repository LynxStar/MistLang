using MyProject.Models;
using MyProject.Services;
using Standard;

namespace MyProject;

internal class Program
{
    public static void Main()
    {
        MyProject.Models.User user = new MyProject.Models.User("Alice");
        MyProject.Services.UserService service = new MyProject.Services.UserService();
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
