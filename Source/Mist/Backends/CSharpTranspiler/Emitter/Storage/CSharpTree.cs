using System.Collections.Immutable;
using Mist.Backends.Contracts;
using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.ProgramModel.Model.Enums;

namespace Mist.Backends.CSharpTranspiler.Emitter.Storage;

internal abstract record CsType
{
    public CsType RuntimeType => this is CsNullable reference ? reference.Type : this;

    public CsType NullableReference()
    {
        return this is CsNullable ? this : new CsNullable(this);
    }
}

internal sealed record CsNullable(CsType Type) : CsType;

internal sealed record CsNamed(string Namespace, string Name) : CsType
{
    public CsNamed? Parent { get; init; }

    public string Path => Namespace.Length == 0 ? Name : Namespace + "." + Name;
}

internal sealed record CsConstructed(CsNamed Definition, ImmutableArray<CsType> Arguments) : CsType;

internal sealed record CsNested(CsType Owner, string Name, ImmutableArray<CsType> Arguments) : CsType;

internal sealed record CsAnonymous(ImmutableArray<string> Names) : CsType;

internal sealed record CsArray(CsType Element) : CsType;

internal sealed record CsVoid : CsType;

internal sealed record CsProgram(CsNamed? Main, ImmutableArray<CsFile> Files);

internal sealed record CsFile(DeclarationOrigin Origin, CsDeclaration Declaration);

internal sealed record CsDeclaration(
    CsNamed Type, Accessibility Access, CsKind Kind, bool Static, bool Sealed, ImmutableArray<CsType> Contracts,
    ImmutableArray<CsField> Fields, ImmutableArray<CsMethod> Methods)
{
    public ImmutableArray<CsAttribute> Attributes { get; init; } = [];

    public int Arity { get; init; }

    public int? Pack { get; init; }

    public int? ExplicitSize { get; init; }

    public bool Flags { get; init; }

    public bool Readonly { get; init; }
}

internal sealed record CsField(Accessibility Access, bool Static, bool Readonly, CsType Type, string Name, CsExpression? Initial)
{
    public AccessorLayout? Property { get; init; }

    public ImmutableArray<CsAttribute> Attributes { get; init; } = [];

    public int? Offset { get; init; }
}

internal sealed record CsSignature(CsType Owner, string Name, CsType? Result, bool Static, ImmutableArray<CsType> Parameters, bool Async = false, bool RefResult = false, bool ReadonlyResult = false)
{
    public ImmutableArray<ImmutableArray<CsType>> LentParts { get; init; } = [];

    public Accessibility Access { get; init; }

    public bool Readonly { get; init; }

    public AccessorLayout? Accessor { get; init; }

    public MemberForm Form { get; init; }

    public MethodKey? SharedReader { get; init; }

    public bool Extension { get; init; }

    public bool Params { get; init; }

    public bool External { get; init; }

    public CallAdaptation Adaptation { get; init; }

    public bool ExchangeBridge { get; init; }

    public bool ObjectOverride { get; init; }

    public bool Blocks { get; init; }

    public ImmutableArray<ArgumentPassing> Passing { get; init; } = [];

    public ImmutableArray<CsType> TypeArguments { get; init; } = [];

    public ImmutableArray<CsAttribute> Attributes { get; init; } = [];
}

internal sealed record CsMethod(
    Accessibility Access, CsSignature Signature, ImmutableArray<CsLocal> Parameters, CsDelegation? Initializer, CsBlock Body,
    bool Getter = false, bool Bodyless = false, CsExpression? Initial = null, CsType? Implements = null, bool Conversion = false, bool Override = false)
{
    public ImmutableArray<ImmutableArray<CsAttribute>> ParameterAttributes { get; init; } = [];

    public OperatorLayout? Operator { get; init; }

    public bool Virtual { get; init; }

    public bool Sealed { get; init; }

    public CsBinaryKind? BinaryOperator { get; init; }

    public bool Complement { get; init; }

    public AccessorLayout? Accessors { get; init; }

    public CsBlock? Setter { get; init; }

    public ImmutableArray<CsLocal> SetterParameters { get; init; } = [];

    public bool JsonConstructor { get; init; }
}

internal sealed class CsLocal(string hint, CsType type, bool temporary)
{
    public ImmutableArray<CsLocal> Loans { get; init; } = [];

    public IEnumerable<CsLocal> Expanded => Loans.Prepend(this);

    public Held Storage { get; init; }

    public bool Scoped { get; init; }

    public ArgumentPassing Passing { get; init; }

    public string Hint { get; } = hint;

    public CsType Type { get; } = type;

    public bool Temporary { get; } = temporary;
}

internal abstract record CsStatement;

internal sealed record CsBlock(ImmutableArray<CsStatement> Statements) : CsStatement;

internal sealed record CsDeclarationStatement(CsLocal Local, CsExpression? Initial) : CsStatement;

internal sealed record CsAssign(CsExpression Target, CsExpression Value) : CsStatement;

internal sealed record CsEvaluate(CsExpression Value) : CsStatement;

internal sealed record CsIf(CsExpression Condition, CsBlock Then, CsBlock? Else) : CsStatement;

internal sealed record CsWhile(CsExpression Condition, CsBlock Body) : CsStatement;

internal sealed record CsThrow(CsNamed Exception) : CsStatement;

internal sealed record CsBreak : CsStatement;

internal sealed record CsTry(CsBlock Body, CsBlock Finally) : CsStatement;

internal sealed record CsCatch(CsBlock Body, CsLocal Error, CsBlock Handler) : CsStatement;

internal sealed record CsReturn(CsExpression? Value) : CsStatement;

internal sealed record CsDelegation(CsSignature Target, ImmutableArray<CsExpression> Arguments) : CsStatement;

internal abstract record CsExpression;

internal sealed record CsLiteral(object Value, CsType Type) : CsExpression;

internal sealed record CsDefault(CsType Type) : CsExpression;

internal sealed record CsTypeOf(CsType Type) : CsExpression;

internal sealed record CsIs(CsExpression Value, CsType Type) : CsExpression;

internal sealed record CsNotNull(CsExpression Value) : CsExpression;

internal sealed record CsThis : CsExpression;

internal sealed record CsAwait(CsExpression Work) : CsExpression;

internal sealed record CsLambda(ImmutableArray<CsLocal> Parameters, CsBlock Body, bool Async, CsType? LocalResult = null, bool RefResult = false, bool ReadonlyResult = false) : CsExpression
{
    public bool Quoted { get; init; }
}

internal sealed record CsConditional(CsExpression Condition, CsExpression Then, CsExpression Else) : CsExpression;

internal sealed record CsChoose(CsExpression Condition, CsExpression Then, CsExpression Else) : CsExpression;

internal sealed record CsVariable(CsLocal Local) : CsExpression;

internal sealed record CsTypeName(CsType Type) : CsExpression;

internal sealed record CsMember(CsExpression Receiver, string Name) : CsExpression
{
    public ImmutableArray<CsType> TypeArguments { get; init; } = [];
}

internal sealed record CsElement(CsExpression Array, CsExpression Index) : CsExpression
{
    private ImmutableArray<CsExpression> Additional { get; init; } = [];

    public ImmutableArray<CsExpression> Indices => [Index, .. Additional];

    public static CsElement At(CsExpression array, ImmutableArray<CsExpression> indices)
    {
        return indices is [var single] ? new CsElement(array, single)
            : new CsElement(array, indices[0]) { Additional = indices.RemoveAt(0) };
    }
}

internal sealed record CsNewArray(CsType Element, CsExpression Size, bool OnStack = false) : CsExpression;

internal sealed record CsNew(CsType Type, ImmutableArray<CsExpression> Arguments) : CsExpression;

internal sealed record CsOperator(string Symbol) : CsExpression;

internal sealed record CsCall(CsExpression Target, ImmutableArray<CsExpression> Arguments) : CsExpression;

internal sealed record CsCast(CsType Type, CsExpression Value, bool Checked = false) : CsExpression
{
    public bool Wrap => !Checked && Narrows(Type);

    public static bool Narrows(CsType type)
    {
        return type is CsNamed { Namespace: "System", Name: "Byte" or "SByte" or "Int16" or "UInt16" };
    }
}

internal sealed record CsReference(CsExpression Value, ArgumentPassing Passing) : CsExpression
{
    public static CsExpression Unbox(CsType type, CsExpression value)
    {
        return UnsafeCall("Unbox", type, [value]);
    }

    public static CsExpression Missing(CsType type)
    {
        return UnsafeCall("NullRef", type, []);
    }

    private static CsCall UnsafeCall(string name, CsType type, ImmutableArray<CsExpression> arguments)
    {
        var runtime = new CsTypeName(new CsNamed("System.Runtime.CompilerServices", "Unsafe"));
        return new CsCall(new CsMember(runtime, name) { TypeArguments = [type] }, arguments);
    }
}

internal sealed record CsUnary(CsUnaryKind Kind, CsExpression Value) : CsExpression;

internal sealed record CsBinary(CsBinaryKind Kind, CsExpression Left, CsExpression Right, bool Wrap = false) : CsExpression;

internal enum CsUnaryKind
{
    Not,
    Negate,
    Complement,
}

internal enum CsBinaryKind
{
    Add,
    Subtract,
    Multiply,
    Divide,
    Remainder,
    Equal,
    NotEqual,
    Less,
    Greater,
    LessOrEqual,
    GreaterOrEqual,
    LeftShift,
    RightShift,
    BitwiseAnd,
    BitwiseOr,
    ExclusiveOr,
    AndAlso,
    OrElse,
}