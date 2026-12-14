using System.Text;

namespace StatisticsAnalysisTool.Imortais.Performance;

internal static class WindowsCommandLine
{
    // Windows command-line quoting (CommandLineToArgvW rules) for ShellExecute,
    // which takes a single argument string.
    internal static string Quote(params string[] arguments)
    {
        var line = new StringBuilder();
        foreach (var argument in arguments)
        {
            if (line.Length > 0)
                line.Append(' ');
            if (argument.Length > 0 && argument.IndexOfAny([' ', '\t', '"']) < 0)
            {
                line.Append(argument);
                continue;
            }
            line.Append('"');
            var backslashes = 0;
            foreach (var character in argument)
            {
                if (character == '\\')
                {
                    backslashes++;
                    continue;
                }
                line.Append('\\', character == '"' ? backslashes * 2 + 1 : backslashes);
                backslashes = 0;
                line.Append(character);
            }
            line.Append('\\', backslashes * 2).Append('"');
        }
        return line.ToString();
    }
}
