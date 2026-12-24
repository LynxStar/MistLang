using Standard;

namespace Snippet;

public readonly struct HttpStatus : System.IEquatable<HttpStatus>
{
    private readonly byte numberλ;

    private HttpStatus(byte number) => numberλ = number;

    public static readonly HttpStatus Ok = new HttpStatus(0);
    public static readonly HttpStatus Created = new HttpStatus(1);
    public static readonly HttpStatus BadRequest = new HttpStatus(2);
    public static readonly HttpStatus NotFound = new HttpStatus(3);
    public static readonly HttpStatus InternalError = new HttpStatus(4);

    private static readonly int OkλHeld = 200;
    private static readonly int CreatedλHeld = 201;
    private static readonly int BadRequestλHeld = 400;
    private static readonly int NotFoundλHeld = 401;
    private static readonly int InternalErrorλHeld = 500;

    public int Value => numberλ switch
    {
        1 => Snippet.HttpStatus.CreatedλHeld,
        2 => Snippet.HttpStatus.BadRequestλHeld,
        3 => Snippet.HttpStatus.NotFoundλHeld,
        4 => Snippet.HttpStatus.InternalErrorλHeld,
        _ => Snippet.HttpStatus.OkλHeld,
    };

    public static implicit operator int(HttpStatus e) => e.Value;

    public static explicit operator HttpStatus?(int value)
    {
        if(Equals(value, Snippet.HttpStatus.OkλHeld)) return Snippet.HttpStatus.Ok;
        if(Equals(value, Snippet.HttpStatus.CreatedλHeld)) return Snippet.HttpStatus.Created;
        if(Equals(value, Snippet.HttpStatus.BadRequestλHeld)) return Snippet.HttpStatus.BadRequest;
        if(Equals(value, Snippet.HttpStatus.NotFoundλHeld)) return Snippet.HttpStatus.NotFound;
        if(Equals(value, Snippet.HttpStatus.InternalErrorλHeld)) return Snippet.HttpStatus.InternalError;
        return null;
    }

    public bool Equals(HttpStatus other) => numberλ == other.numberλ;

    public override bool Equals(object? other) => other is HttpStatus variant && Equals(variant);

    public override int GetHashCode() => numberλ.GetHashCode();

    public static bool operator ==(HttpStatus left, HttpStatus right) => left.Equals(right);

    public static bool operator !=(HttpStatus left, HttpStatus right) => !left.Equals(right);

    public override string ToString() => numberλ switch
    {
        1 => "Created",
        2 => "BadRequest",
        3 => "NotFound",
        4 => "InternalError",
        _ => "Ok",
    };
}
