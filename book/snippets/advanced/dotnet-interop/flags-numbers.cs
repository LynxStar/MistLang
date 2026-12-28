#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        System.IO.FileAttributes found = (System.IO.FileAttributes.ReadOnly | System.IO.FileAttributes.Hidden);
        int stored = ((int)found);
        System.Nullable<System.IO.FileAttributes> t4;
        t4 = new System.Nullable<System.IO.FileAttributes>(((System.IO.FileAttributes)stored));
        System.IO.FileAttributes t7;
        if (t4.HasValue)
        {
            t7 = t4.Value;
        }
        else
        {
            System.IO.FileAttributes t10 = default(System.IO.FileAttributes);
            t7 = t10;
        }
        System.IO.FileAttributes loaded = t7;
        string t11 = MistText.Format(stored);
        string t12 = MistText.Format(loaded);
        Console.WriteLine(((t11 + ": ") + t12));
        System.Nullable<System.IO.FileAttributes> t15;
        System.IO.FileAttributes t16 = ((System.IO.FileAttributes)1073741824);
        t15 = new System.Nullable<System.IO.FileAttributes>(t16);
        System.IO.FileAttributes t18;
        if (t15.HasValue)
        {
            t18 = t15.Value;
        }
        else
        {
            System.IO.FileAttributes t21 = default(System.IO.FileAttributes);
            t18 = t21;
        }
        System.IO.FileAttributes unnamed = t18;
        unnamed = (unnamed | System.IO.FileAttributes.Hidden);
        Console.WriteLine(MistText.Format(unnamed));
        {
            System.IO.FileAttributes t26 = unnamed;
            int index = 0;
            while (true)
            {
                System.IO.FileAttributes t27;
                if ((index == 0))
                {
                    t27 = System.IO.FileAttributes.ReadOnly;
                }
                else
                {
                    if ((index == 1))
                    {
                        t27 = System.IO.FileAttributes.Hidden;
                    }
                    else
                    {
                        if ((index == 2))
                        {
                            t27 = System.IO.FileAttributes.System;
                        }
                        else
                        {
                            if ((index == 3))
                            {
                                t27 = System.IO.FileAttributes.Directory;
                            }
                            else
                            {
                                if ((index == 4))
                                {
                                    t27 = System.IO.FileAttributes.Archive;
                                }
                                else
                                {
                                    if ((index == 5))
                                    {
                                        t27 = System.IO.FileAttributes.Device;
                                    }
                                    else
                                    {
                                        if ((index == 6))
                                        {
                                            t27 = System.IO.FileAttributes.Normal;
                                        }
                                        else
                                        {
                                            if ((index == 7))
                                            {
                                                t27 = System.IO.FileAttributes.Temporary;
                                            }
                                            else
                                            {
                                                if ((index == 8))
                                                {
                                                    t27 = System.IO.FileAttributes.SparseFile;
                                                }
                                                else
                                                {
                                                    if ((index == 9))
                                                    {
                                                        t27 = System.IO.FileAttributes.ReparsePoint;
                                                    }
                                                    else
                                                    {
                                                        if ((index == 10))
                                                        {
                                                            t27 = System.IO.FileAttributes.Compressed;
                                                        }
                                                        else
                                                        {
                                                            if ((index == 11))
                                                            {
                                                                t27 = System.IO.FileAttributes.Offline;
                                                            }
                                                            else
                                                            {
                                                                if ((index == 12))
                                                                {
                                                                    t27 = System.IO.FileAttributes.NotContentIndexed;
                                                                }
                                                                else
                                                                {
                                                                    if ((index == 13))
                                                                    {
                                                                        t27 = System.IO.FileAttributes.Encrypted;
                                                                    }
                                                                    else
                                                                    {
                                                                        if ((index == 14))
                                                                        {
                                                                            t27 = System.IO.FileAttributes.IntegrityStream;
                                                                        }
                                                                        else
                                                                        {
                                                                            if ((index == 15))
                                                                            {
                                                                                t27 = System.IO.FileAttributes.NoScrubData;
                                                                            }
                                                                            else
                                                                            {
                                                                                break;
                                                                            }
                                                                        }
                                                                    }
                                                                }
                                                            }
                                                        }
                                                    }
                                                }
                                            }
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
                index = (index + 1);
                bool t62 = object.Equals((t26 & t27), t27);
                System.IO.FileAttributes one = t27;
                if (t62)
                {
                    Console.WriteLine(("visited " + MistText.Format(one)));
                }
            }
        }
    }
}
