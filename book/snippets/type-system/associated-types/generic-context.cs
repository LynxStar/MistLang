using Standard;

namespace Snippet;

internal interface IStringable
{
    string Stringify();
}

internal interface IProducer<Output>
    where Output : IStringable
{
    Output CreateOutput(string msg);
}

internal class Helpers
{
    public static string Describe<T, __associated_0_0>(T producer)
        where T : IProducer<__associated_0_0>
        where __associated_0_0 : IStringable
    {
        __associated_0_0 output = producer.CreateOutput("test");
        return output.Stringify();
    }

    public Helpers()
    {
    }

    public static Helpers __CreateDefault()
    {
        return new Helpers();
    }
}
