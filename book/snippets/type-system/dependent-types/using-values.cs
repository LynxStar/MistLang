#nullable enable annotations
using Console = System.Console;
public static class __MistEntry
{
    public static int Main(string[] args)
    {
        Console.WriteLine(new Snippet.Matrix_Of_Runtime_Int32_And_Runtime_Int32(2, 3).Describe());
        return 0;
    }
}

#nullable enable annotations
namespace Snippet;
public class Matrix_Of_Runtime_Int32_And_Runtime_Int32
{
    internal int __value_Snippet_Matrix____Rows;
    internal int __value_Snippet_Matrix____Cols;
    public string Describe()
    {
        string t2 = MistText.Format(this.__value_Snippet_Matrix____Rows);
        string t4 = MistText.Format(this.__value_Snippet_Matrix____Cols);
        return (((("Matrix<" + t2) + ",") + t4) + ">");
    }
    public Matrix_Of_Runtime_Int32_And_Runtime_Int32(int Rows, int Cols)
    {
        this.__value_Snippet_Matrix____Rows = Rows;
        this.__value_Snippet_Matrix____Cols = Cols;
    }
}
