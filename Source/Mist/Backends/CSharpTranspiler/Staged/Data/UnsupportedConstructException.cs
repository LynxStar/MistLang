namespace Mist.Backends.CSharpTranspiler.Staged.Data;

public sealed class UnsupportedConstructException : NotSupportedException
{
    public UnsupportedConstructException()
    {
    }

    public UnsupportedConstructException(string message) : base(message)
    {
    }

    public UnsupportedConstructException(string message, Exception innerException) : base(message, innerException)
    {
    }
}