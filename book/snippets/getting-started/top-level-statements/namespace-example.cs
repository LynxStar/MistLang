using global::Standard;

using global::MyApp;

global::MyApp.Helper helper = new global::MyApp.Helper("world");
global::System.Console.WriteLine(helper.Greet());
global::System.Environment.ExitCode = 0;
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
