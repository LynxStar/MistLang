#nullable enable annotations
public static class __MistEntry
{
    public static int Main(string[] args)
    {
        int[][] t1 = new int[3][];
        int[] t2 = new int[2];
        t2[0] = 1;
        t2[1] = 2;
        t1[0] = t2;
        int[] t3 = new int[2];
        t3[0] = 3;
        t3[1] = 4;
        t1[1] = t3;
        int[] t4 = new int[2];
        t4[0] = 5;
        t4[1] = 6;
        t1[2] = t4;
        int[][] matrix = t1;
        return 0;
    }
}
