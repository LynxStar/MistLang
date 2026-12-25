using Standard;

static ResultʹOwnedʹUnrestricted__Standard_Void__Standard_String Save(string name)
{
    if (name == "")
    {
        return ResultʹOwnedʹUnrestricted__Standard_Void__Standard_String.Failure("a document needs a name");
    }
    return ResultʹOwnedʹUnrestricted__Standard_Void__Standard_String.Success(Void.Instance);
}
System.Console.WriteLine($"named: {Save("notes").IsSuccess}");
System.Console.WriteLine($"unnamed: {Save("").IsSuccess}");
