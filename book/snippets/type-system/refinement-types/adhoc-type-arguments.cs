#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        FixedArray_Of_Int32_And_Runtime_Int32 arr = new FixedArray_Of_Int32_And_Runtime_Int32(5);
        Console.WriteLine(arr.Describe());
        Matrix_Of_Runtime_Int32_And_Runtime_Int32 mat = new Matrix_Of_Runtime_Int32_And_Runtime_Int32(3, 4);
        string t5 = MistText.Format(mat.GetRows());
        string t8 = MistText.Format(mat.GetCols());
        Console.WriteLine((((("Matrix<" + t5) + "x") + t8) + ">"));
    }
}

#nullable enable annotations
namespace Snippet;
public class FixedArray_Of_Int32_And_Runtime_Int32
{
    internal int __value_Snippet_FixedArray____Size;
    public string Describe()
    {
        return (("FixedArray<Size=" + MistText.Format(this.__value_Snippet_FixedArray____Size)) + ">");
    }
    public FixedArray_Of_Int32_And_Runtime_Int32(int Size)
    {
        this.__value_Snippet_FixedArray____Size = Size;
    }
}

#nullable enable annotations
namespace Snippet;
public class Matrix_Of_Runtime_Int32_And_Runtime_Int32
{
    internal int __value_Snippet_Matrix____Rows;
    internal int __value_Snippet_Matrix____Cols;
    public int GetRows()
    {
        return this.__value_Snippet_Matrix____Rows;
    }
    public int GetCols()
    {
        return this.__value_Snippet_Matrix____Cols;
    }
    public Matrix_Of_Runtime_Int32_And_Runtime_Int32(int Rows, int Cols)
    {
        this.__value_Snippet_Matrix____Rows = Rows;
        this.__value_Snippet_Matrix____Cols = Cols;
    }
}
