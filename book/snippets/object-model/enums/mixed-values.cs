using global::Standard;

namespace Snippet;

public sealed record class HttpStatus(int Value)
{
    public static readonly HttpStatus Ok = new HttpStatus(200);
    public static readonly HttpStatus Created = new HttpStatus(201);
    public static readonly HttpStatus BadRequest = new HttpStatus(400);
    public static readonly HttpStatus NotFound = new HttpStatus(401);
    public static readonly HttpStatus InternalError = new HttpStatus(500);

    public static implicit operator int(HttpStatus e) => e.Value;

    public static explicit operator HttpStatus?(int value)
    {
        if(Equals(value, global::Snippet.HttpStatus.Ok.Value)) return global::Snippet.HttpStatus.Ok;
        if(Equals(value, global::Snippet.HttpStatus.Created.Value)) return global::Snippet.HttpStatus.Created;
        if(Equals(value, global::Snippet.HttpStatus.BadRequest.Value)) return global::Snippet.HttpStatus.BadRequest;
        if(Equals(value, global::Snippet.HttpStatus.NotFound.Value)) return global::Snippet.HttpStatus.NotFound;
        if(Equals(value, global::Snippet.HttpStatus.InternalError.Value)) return global::Snippet.HttpStatus.InternalError;
        return null;
    }

    public override string ToString()
    {
        if(ReferenceEquals(this, global::Snippet.HttpStatus.Ok)) return "Ok";
        if(ReferenceEquals(this, global::Snippet.HttpStatus.Created)) return "Created";
        if(ReferenceEquals(this, global::Snippet.HttpStatus.BadRequest)) return "BadRequest";
        if(ReferenceEquals(this, global::Snippet.HttpStatus.NotFound)) return "NotFound";
        if(ReferenceEquals(this, global::Snippet.HttpStatus.InternalError)) return "InternalError";
        return Value.ToString(global::System.Globalization.CultureInfo.InvariantCulture);
    }
}
