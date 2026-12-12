using global::Standard;

if (args.Length == 0)
{
    global::System.Console.WriteLine("Error: no arguments provided");
    global::System.Environment.ExitCode = 1;
    return;
}
global::System.Console.WriteLine($"Processing: {args[0]}");
global::System.Environment.ExitCode = 0;
return;
