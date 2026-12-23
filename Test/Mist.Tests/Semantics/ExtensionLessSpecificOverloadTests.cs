using Mist.ProgramModel.Model.Expressions;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "3")]
public sealed class ExtensionLessSpecificOverloadTests : ProgramModelProbe
{
    protected override string Fixtures { get; } = """
        public class Animal { }

        public class Dog : Animal { }

        public class Puppy : Dog { }

        public class Box<T> { }

        public class Crate<T> : Box<T> { }

        extension(Animal self)
        {
            public string Put(int n) { return "animal"; }

            public string Put(int a, int b) { return "animal"; }

            public string Same(int n) { return "animal"; }

            public string Map(func<int, int> f) { return "animal"; }

            public string Twice(func<int, int> f) { return "animal"; }

            public string Wide(long n) { return "animal"; }

            public string Lend(ref int n) { return "animal"; }
        }

        extension(Dog self)
        {
            public string Put(string s) { return "dog"; }

            public string Same(int n) { return "dog"; }

            public string Map(func<int, string> f) { return "dog"; }

            public string Twice(func<string, string> f) { return "dog"; }

            public string Wide(double n) { return "dog"; }

            public string Lend(int n) { return "dog"; }
        }

        extension(Puppy self)
        {
            public string Put(bool b) { return "puppy"; }
        }

        <T> extension(Box<T> self)
        {
            public string Put(int n) { return "box"; }
        }

        <T> extension(Crate<T> self)
        {
            public string Put(string s) { return "crate"; }
        }
        """;

    protected override string Preamble { get; } = """
        var dog = new Dog();
        var puppy = new Puppy();
        var crate = new Crate<int>();
        int n = 1;
        """;

    public ExtensionLessSpecificOverloadTests()
        : base("MistExtensionTiers_")
    {
    }

    [Theory]
    [InlineData("crate.Put(3)", "Box")]
    [InlineData("crate.Put(\"s\")", "Crate")]
    [InlineData("dog.Put(3)", "Animal")]
    [InlineData("dog.Put(3, 4)", "Animal")]
    [InlineData("dog.Put(\"s\")", "Dog")]
    [InlineData("puppy.Put(3)", "Animal")]
    [InlineData("puppy.Put(\"s\")", "Dog")]
    [InlineData("puppy.Put(true)", "Puppy")]
    [InlineData("dog.Same(3)", "Dog")]
    [InlineData("dog.Wide(3)", "Dog")]
    [InlineData("dog.Map(x => x)", "Animal")]
    [InlineData("dog.Map(x => \"s\")", "Dog")]
    [InlineData("dog.Twice(x => 2 * x)", "Animal")]
    [InlineData("dog.Twice(x => { return 2 * x; })", "Animal")]
    [InlineData("dog.Twice(x => x)", "Dog")]
    [InlineData("dog.Lend(ref n)", "Animal")]
    [InlineData("dog.Lend(n)", "Dog")]
    public void ALessSpecificBlockAnswersOnlyWhatNoMoreSpecificOneTakes(string call, string receiver)
    {
        var invocation = InitializerOf<InvocationExpression>($"var chosen = {call};");

        Assert.StartsWith(receiver, invocation.Method!.ReceiverBlock!.ResolvedReceiverType!.Name, StringComparison.Ordinal);
    }

    [Fact]
    public void AMethodGroupReachesTheLessSpecificBlockItsFunctionTypeNames()
    {
        var reference = InitializerOf<FunctionReferenceExpression>("func<int, string> chosen = dog.Put;");

        Assert.Equal("Animal", reference.Method.ReceiverBlock!.ResolvedReceiverType!.Name);
    }

    [Fact]
    public void ACallNoBlockAnswersKeepsTheMostSpecificBlock()
    {
        var invocation = InitializerOf<InvocationExpression>("var chosen = dog.Put(true);");

        Assert.Equal("Dog", invocation.Method!.ReceiverBlock!.ResolvedReceiverType!.Name);
    }
}