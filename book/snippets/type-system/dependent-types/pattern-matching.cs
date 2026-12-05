using Standard;

Snippet.FixedBuffer<Const_5> target = new Snippet.FixedBuffer<Const_5>();
{
    if (target is Snippet.FixedBuffer<Const_5> matched)
    {
        System.Console.WriteLine("target is FixedBuffer<5> = true");
    }
}
