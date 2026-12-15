using System;

namespace DotNetGE.Build;

internal static class Program
{
    private static int Main(string[] args) => BuildProgram.Run(args, Console.Out);
}
