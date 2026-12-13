using global::Standard;

namespace Snippet;

public interface IStringable
{
    string Stringify();
}

public interface IProducer<Output>
    where Output : global::Snippet.IStringable
{
    Output CreateOutput(string msg);
}

internal class MessageProducer : global::Snippet.IProducer<global::Snippet.MessageProducer.Output>
{
    public global::Snippet.MessageProducer.Output CreateOutput(string msg)
    {
        return new global::Snippet.MessageProducer.Output(msg);
    }

    public MessageProducer()
    {
    }

    public static MessageProducer __CreateDefault()
    {
        return new MessageProducer();
    }

    public class Output : global::Snippet.IStringable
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
        global::Snippet.MessageProducer producer = new global::Snippet.MessageProducer();
        global::Snippet.MessageProducer.Output output = producer.CreateOutput("hello");
        global::System.Console.WriteLine(output.Stringify());
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
