using Standard;

namespace Snippet;

public interface IStringable
{
    string Stringify();
}

public interface IProducer<Output>
    where Output : IStringable
{
    Output CreateOutput(string msg);
}

internal class MessageProducer : IProducer<MessageProducer.Output>
{
    public MessageProducer.Output CreateOutput(string msg)
    {
        return new MessageProducer.Output(msg);
    }

    public MessageProducer()
    {
    }

    public static MessageProducer __CreateDefault()
    {
        return new MessageProducer();
    }

    public class Output : IStringable
    {
        public string Value;

        public Output(string value)
        {
            this.Value = "";
            this.Value = value;
        }

        public string Stringify()
        {
            return $"Output({this.Value})";
        }
    }
}

public class Program
{
    public static void Main(string[] args)
    {
        MessageProducer producer = new MessageProducer();
        MessageProducer.Output output = producer.CreateOutput("hello");
        System.Console.WriteLine(output.Stringify());
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
