using System.Collections;

namespace Mist.Tests.InteropFixtures.DisposableDrop;

public class DirectlyDisposable : System.IDisposable
{
    public void Dispose()
    {
    }
}

public struct DirectlyDisposableStruct : System.IDisposable
{
    public readonly void Dispose()
    {
    }
}

public class NeverDisposable
{
    public void Close()
    {
    }
}

public interface IReleasable : System.IDisposable
{
    void Release();
}

public class DisposableThroughInterface : IReleasable
{
    public void Release()
    {
    }

    public void Dispose()
    {
    }
}

public class DisposableThroughEnumerator : IEnumerator<int>
{
    public int Current => 0;

    object IEnumerator.Current => Current;

    public bool MoveNext()
    {
        return false;
    }

    public void Reset()
    {
    }

    public void Dispose()
    {
    }
}

public interface IDisposable
{
    void Dispose();
}

public class LookalikeDisposable : IDisposable
{
    public void Dispose()
    {
    }
}