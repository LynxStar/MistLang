using Standard;

using MyApp;

Helper helper = new Helper("world");
System.Console.WriteLine(helper.Greet());
System.Environment.ExitCode = 0;
return;

namespace MyApp
{
    public class Helper
    {
        private string target;

        public Helper(string target)
        {
            this.target = "";
            this.target = target;
        }

        public string Greet()
        {
            return $"Hello, {this.target}!";
        }
    }
}
