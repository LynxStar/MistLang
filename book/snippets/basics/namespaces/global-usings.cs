using global::MyProject.Models;
using global::MyProject.Services;
using global::Standard;

namespace MyProject;

internal class Program
{
    public static void Main()
    {
        global::MyProject.Models.User user = new global::MyProject.Models.User("Alice");
        global::MyProject.Services.UserService service = new global::MyProject.Services.UserService();
        global::System.Console.WriteLine(service.Greet(user));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
