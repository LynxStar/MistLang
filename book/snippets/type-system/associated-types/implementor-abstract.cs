#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        MessageProducer producer = new MessageProducer();
        MessageProducer.Output output = producer.CreateOutput("hello");
        Console.WriteLine(output.Stringify());
    }
}

#nullable enable annotations
namespace Snippet;
public interface IStringable
{
    public string Stringify();
}

#nullable enable annotations
namespace Snippet;
public interface IProducer
{
}

#nullable enable annotations
namespace Snippet;
internal class MessageProducer : IProducer
{
    public MessageProducer.Output CreateOutput(string msg)
    {
        return new MessageProducer.Output(msg);
    }
    public class Output : IStringable
    {
        public string Value;
        public Output(string value)
        {
            this.Value = value;
        }
        public string Stringify()
        {
            return (("Output(" + this.Value) + ")");
        }
    }
}
