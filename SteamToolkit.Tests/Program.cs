using System.Reflection;
using SteamToolkit.Tests.Framework;

namespace SteamToolkit.Tests;

public static class Program
{
    /// <summary>
    /// STA is required because parts of the suite construct WPF objects (resource dictionaries,
    /// converters). Filters are plain substrings matched against "FixtureType.MethodName":
    ///   dotnet run --project SteamToolkit.Tests -- Vdf Theme
    /// </summary>
    [STAThread]
    public static int Main(string[] args)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        Console.WriteLine();
        Console.WriteLine("  Car's Steam Toolkit - test suite");
        Console.WriteLine("  " + new string('=', 64));
        Console.WriteLine();

        return TestRunner.Run(Assembly.GetExecutingAssembly(), args);
    }
}
