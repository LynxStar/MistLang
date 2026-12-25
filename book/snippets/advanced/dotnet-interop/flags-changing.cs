using Standard;
using System.IO;

namespace Snippet;

public class Program
{
    public static void Main(string[] args)
    {
        FileAttributes now = unchecked((FileAttributes)(((FileAttributes)(FileAttributes.ReadOnly)) | ((FileAttributes)(FileAttributes.Hidden))));
        FileAttributes before = now;
        now &= unchecked((FileAttributes)(~(FileAttributes.Hidden)));
        now |= FileAttributes.System;
        System.Console.WriteLine($"now: {now}");
        System.Console.WriteLine($"before: {before}");
        EnumerationOptions options = new EnumerationOptions();
        System.Console.WriteLine($"skipped: {options.AttributesToSkip}");
        options.AttributesToSkip &= unchecked((FileAttributes)(~(FileAttributes.Hidden)));
        System.Console.WriteLine($"skipped: {options.AttributesToSkip}");
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
