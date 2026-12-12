using global::Standard;

namespace Snippet;

public class AppState
{
    public int ErrorCount;
    public bool Ready;
    public string Status;

    public AppState()
    {
        this.ErrorCount = 5;
        this.Ready = true;
        this.Status = "initialized";
    }

    public static AppState __CreateDefault()
    {
        return new AppState();
    }
}

public class Program
{
    public static void Main(string[] args)
    {
        global::Snippet.AppState state = global::Snippet.AppState.__CreateDefault();
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"ErrorCount={state.ErrorCount} Ready={state.Ready} Status={state.Status}"));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
