using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;

namespace Deventry.Tests;

/// <summary>
/// Before a project's tests, <c>dotnet test</c> has xUnit start its test program with <c>-assemblyInfo</c>, and reads what
/// it prints as JSON. In xunit.v3 3.2.2 a program still ending a second later prints "Waiting 10 seconds for foreground
/// threads to exit..." after it, as one does on a busy CI runner. The JSON then can't be read ("Test process did not return
/// valid JSON"), and the run fails with none of the project's tests run and none named. This leaves that line out.
/// xunit.v3 4 has it fixed (xunit/xunit#3576): remove this once Avalonia.Headless.XUnit lets the tests move to it.
/// </summary>
internal static class TestProgramInfo
{
    private const string Request = "-assemblyInfo";
    private const string Wait = "Waiting 10 seconds for foreground threads to exit";

#pragma warning disable CA2255 // xUnit's own Main takes the console's output as it starts, so this has to come before it.
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void KeepToJson()
    {
        if (IsAskedFor(Environment.GetCommandLineArgs()))
        {
            Console.SetOut(new WithoutTheWait(Console.Out));
        }
    }

    /// <summary>xUnit passes its arguments in a file, named after <c>@@</c>.</summary>
    private static bool IsAskedFor(string[] commandLine)
    {
        try
        {
            return commandLine is [_, "@@", var file] ? File.ReadLines(file).Contains(Request) : commandLine.Contains(Request);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private sealed class WithoutTheWait(TextWriter console) : TextWriter(CultureInfo.InvariantCulture)
    {
        public override Encoding Encoding => console.Encoding;

        public override void Write(char value) => console.Write(value);

        public override void Write(string? value) => console.Write(value);

        public override void WriteLine(string? value)
        {
            if (value?.StartsWith(Wait, StringComparison.Ordinal) != true)
            {
                console.WriteLine(value);
            }
        }

        public override void Flush() => console.Flush();
    }
}
