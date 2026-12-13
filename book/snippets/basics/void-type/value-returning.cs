using global::Standard;

static void DoNothing()
{
    return;
}
DoNothing();
global::Standard.Void result = global::Standard.Void.Instance;
global::System.Console.WriteLine($"DoNothing() returned: {result}");
