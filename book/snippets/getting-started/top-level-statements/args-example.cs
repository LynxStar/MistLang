using global::Standard;

global::System.Console.WriteLine(global::System.FormattableString.Invariant($"Received {args.Length} arguments"));
if (args.Length > 0)
{
    global::System.Console.WriteLine($"First argument: {args[0]}");
}
