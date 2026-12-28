#nullable enable annotations
using Console = System.Console;
public static class __MistEntry
{
    public static int Main(string[] args)
    {
        Snippet.FixedBuffer_Of_Runtime_Int32 target = new Snippet.FixedBuffer_Of_Runtime_Int32(5);
        Snippet.FixedBuffer_Of_Runtime_Int32 matched = default(Snippet.FixedBuffer_Of_Runtime_Int32);
        {
            Snippet.FixedBuffer_Of_Runtime_Int32 t1 = target;
            bool t4;
            if ((t1.__value_Snippet_FixedBuffer___Size == 5))
            {
                matched = t1;
                t4 = true;
            }
            else
            {
                t4 = false;
            }
            if (t4)
            {
                Console.WriteLine("target is FixedBuffer<5> = true");
            }
        }
        return 0;
    }
}
