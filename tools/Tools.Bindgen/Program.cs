using System;
using System.IO;

namespace DotNetGE.Tools.Bindgen;

internal static class Program
{
    private static int Main(string[] args) => Cli.Run(args, Console.Out);
}
