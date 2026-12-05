# Native fills (Requirement 20.7)

The context analyzer reads the ownership check's published signatures for native class slot
fills and interface answers. It reports MIST0612 for a read of an owned context value, naming
the fill, its slot, the key and the member through which the read is reached. A property or
indexer answers only the accessors the slot declares. Ordinary context values are not recorded
in those signatures. The port also records both accessor calls of an exchange target and
refuses exchanges that overwrite a context binding.

The held branch's projected enumerator callback resolution is deliberately absent (owner
ruling, 2026-12-05). Stage 5 judges the program's declared slot answers, not the C# emitter's
implicit adapters. The emitter still adds Dispose and Reset where needed, and a same-named
method on a Mist IEnumerator conformer may be bound by C# instead. The following program
therefore remains accepted and prints two lines of 7, even though .NET can invoke those
methods outside the installed scope:

```mist
using Standard;
using System;
namespace Probe;

public owned class Ticket { public int Value = 7; }

public class Counter : IEnumerator<int>
{
    public bool MoveNext() { return false; }
    public int Current => 0;
    public void Dispose() { Console.WriteLine(Program.Read()); }
    public void Reset() { Console.WriteLine(Program.Read()); }
}

public class Program
{
    public static int Read() with Ticket ticket { return ticket.Value; }
    public static void Main(string[] args)
    {
        with new Ticket();
        var counter = new Counter();
        counter.Dispose();
        counter.Reset();
    }
}
```

For the same reason the answers to the Standard enumeration abstracts themselves (MoveNext,
Current and GetEnumerator of a Standard IEnumerator or IEnumerable conformer) are not judged
either. The model declares those abstracts in Mist; only the C# backend projects them onto the
.NET interfaces, so a Current getter that reads an owned context value stays accepted.

This gap is not an exception for a declared .NET interface conformance. A program that
explicitly conforms to System.IDisposable, for example, has a Dispose slot in its model
and its answer is judged by the rule.
