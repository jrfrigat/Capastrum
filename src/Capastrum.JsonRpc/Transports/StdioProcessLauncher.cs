using System.Diagnostics;
using System.Text;

namespace Capastrum.JsonRpc.Transports;

/// <summary>
/// Builds process start information for newline-delimited stdio transports.
/// </summary>
/// <remarks>
/// On Windows the command is resolved through <c>PATH</c> and <c>PATHEXT</c>, and batch files
/// (<c>.cmd</c> and <c>.bat</c>) are started through the command interpreter so that standard
/// input, output and error can still be redirected. On other systems the command is passed
/// through unchanged.
/// </remarks>
public static class StdioProcessLauncher
{
    private static readonly string[] FallbackPathExtensions = [".COM", ".EXE", ".BAT", ".CMD"];

    /// <summary>
    /// Creates start information for a child process used as a stdio transport.
    /// </summary>
    /// <param name="fileName">The executable name or path.</param>
    /// <param name="arguments">The command arguments.</param>
    /// <param name="workingDirectory">The child process working directory.</param>
    /// <param name="environment">Additional environment variables.</param>
    /// <param name="redirectStandardInput">Whether standard input is redirected.</param>
    /// <param name="redirectStandardOutput">Whether standard output is redirected.</param>
    /// <param name="redirectStandardError">Whether standard error is redirected.</param>
    /// <param name="createNoWindow">Whether the child process is started without a window.</param>
    /// <returns>The start information for <see cref="Process.Start(ProcessStartInfo)"/>.</returns>
    /// <exception cref="ArgumentException"><paramref name="fileName"/> is empty or white space.</exception>
    /// <remarks>
    /// Arguments of a batch file are passed through <c>cmd.exe</c>, which expands <c>%VAR%</c>
    /// and, with delayed expansion enabled, <c>!VAR!</c>. Avoid those sequences in arguments of
    /// a wrapper command.
    /// </remarks>
    public static ProcessStartInfo CreateStartInfo(
        string fileName,
        IReadOnlyList<string>? arguments = null,
        string? workingDirectory = null,
        IReadOnlyDictionary<string, string>? environment = null,
        bool redirectStandardInput = false,
        bool redirectStandardOutput = false,
        bool redirectStandardError = false,
        bool createNoWindow = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);

        var resolved = ResolveExecutable(fileName);
        var startInfo = IsBatchFile(resolved)
            ? CreateCommandInterpreterStartInfo(resolved, arguments)
            : CreateDirectStartInfo(resolved, arguments);

        startInfo.UseShellExecute = false;
        startInfo.RedirectStandardInput = redirectStandardInput;
        startInfo.RedirectStandardOutput = redirectStandardOutput;
        startInfo.RedirectStandardError = redirectStandardError;
        startInfo.CreateNoWindow = createNoWindow;

        if (!string.IsNullOrEmpty(workingDirectory))
        {
            startInfo.WorkingDirectory = workingDirectory;
        }

        if (environment is not null)
        {
            foreach (var variable in environment)
            {
                startInfo.Environment[variable.Key] = variable.Value;
            }
        }

        return startInfo;
    }

    /// <summary>
    /// Resolves an executable through <c>PATH</c> and <c>PATHEXT</c>.
    /// </summary>
    /// <param name="fileName">The executable name or path.</param>
    /// <param name="searchPath">The search path; the process <c>PATH</c> is used when null.</param>
    /// <param name="pathExtensions">The extensions to try; the process <c>PATHEXT</c> is used when null.</param>
    /// <returns>
    /// The resolved path on Windows, or <paramref name="fileName"/> when it cannot be resolved
    /// or when the current system is not Windows.
    /// </returns>
    /// <exception cref="ArgumentException"><paramref name="fileName"/> is empty or white space.</exception>
    public static string ResolveExecutable(
        string fileName,
        string? searchPath = null,
        string? pathExtensions = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);

        if (!OperatingSystem.IsWindows())
        {
            return fileName;
        }

        var extensions = ParsePathExtensions(pathExtensions);
        var hasExtension = Path.HasExtension(fileName);
        var isQualified = Path.IsPathRooted(fileName)
            || fileName.Contains(Path.DirectorySeparatorChar)
            || fileName.Contains(Path.AltDirectorySeparatorChar);

        if (hasExtension)
        {
            return isQualified ? fileName : FindInPath(fileName, searchPath) ?? fileName;
        }

        if (isQualified)
        {
            return FindWithExtensions(fileName, extensions) ?? fileName;
        }

        return FindInPathWithExtensions(fileName, searchPath, extensions) ?? fileName;
    }

    private static ProcessStartInfo CreateDirectStartInfo(
        string fileName,
        IReadOnlyList<string>? arguments)
    {
        var startInfo = new ProcessStartInfo(fileName);

        if (arguments is not null)
        {
            foreach (var argument in arguments)
            {
                startInfo.ArgumentList.Add(argument);
            }
        }

        return startInfo;
    }

    private static ProcessStartInfo CreateCommandInterpreterStartInfo(
        string fileName,
        IReadOnlyList<string>? arguments)
    {
        var interpreter = Environment.GetEnvironmentVariable("COMSPEC");
        if (string.IsNullOrWhiteSpace(interpreter))
        {
            interpreter = "cmd.exe";
        }

        var commandLine = new StringBuilder(QuoteForCommandLine(fileName));
        if (arguments is not null)
        {
            foreach (var argument in arguments)
            {
                commandLine.Append(' ');
                commandLine.Append(QuoteForCommandLine(argument));
            }
        }

        return new ProcessStartInfo(interpreter)
        {
            Arguments = "/d /s /c \"" + commandLine + "\"",
        };
    }

    private static bool IsBatchFile(string fileName)
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        var extension = Path.GetExtension(fileName);
        return extension.Equals(".cmd", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".bat", StringComparison.OrdinalIgnoreCase);
    }

    private static string? FindInPath(string fileName, string? searchPath)
    {
        foreach (var directory in EnumerateSearchDirectories(searchPath))
        {
            var candidate = Path.Combine(directory, fileName);
            if (File.Exists(candidate))
            {
                return Path.GetFullPath(candidate);
            }
        }

        return null;
    }

    private static string? FindInPathWithExtensions(
        string fileName,
        string? searchPath,
        IReadOnlyList<string> extensions)
    {
        foreach (var directory in EnumerateSearchDirectories(searchPath))
        {
            foreach (var extension in extensions)
            {
                var candidate = Path.Combine(directory, fileName + extension);
                if (File.Exists(candidate))
                {
                    return Path.GetFullPath(candidate);
                }
            }
        }

        return null;
    }

    private static string? FindWithExtensions(string fileName, IReadOnlyList<string> extensions)
    {
        foreach (var extension in extensions)
        {
            var candidate = fileName + extension;
            if (File.Exists(candidate))
            {
                return Path.GetFullPath(candidate);
            }
        }

        return null;
    }

    private static IEnumerable<string> EnumerateSearchDirectories(string? searchPath)
    {
        var value = searchPath ?? Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(value))
        {
            yield break;
        }

        foreach (var entry in value.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var directory = entry.Trim().Trim('"');
            if (directory.Length > 0)
            {
                yield return directory;
            }
        }
    }

    private static string[] ParsePathExtensions(string? pathExtensions)
    {
        var value = pathExtensions ?? Environment.GetEnvironmentVariable("PATHEXT");
        if (string.IsNullOrWhiteSpace(value))
        {
            return FallbackPathExtensions;
        }

        List<string> extensions = new();
        foreach (var entry in value.Split(
            ';',
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            extensions.Add(entry.StartsWith('.') ? entry : "." + entry);
        }

        return extensions.Count == 0 ? FallbackPathExtensions : extensions.ToArray();
    }

    private static string QuoteForCommandLine(string value)
    {
        var builder = new StringBuilder(value.Length + 2);
        builder.Append('"');

        var backslashes = 0;
        foreach (var character in value)
        {
            if (character == '\\')
            {
                backslashes++;
                continue;
            }

            if (character == '"')
            {
                builder.Append('\\', (backslashes * 2) + 1);
                builder.Append('"');
                backslashes = 0;
                continue;
            }

            if (backslashes > 0)
            {
                builder.Append('\\', backslashes);
                backslashes = 0;
            }

            builder.Append(character);
        }

        if (backslashes > 0)
        {
            builder.Append('\\', backslashes * 2);
        }

        builder.Append('"');
        return builder.ToString();
    }
}
