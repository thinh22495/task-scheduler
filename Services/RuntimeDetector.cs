using System;
using System.Collections.Generic;
using System.IO;
using TaskSchedulerApp.Models;

namespace TaskSchedulerApp.Services;

public static class RuntimeDetector
{
    private static readonly Dictionary<string, string?> _cache = new(StringComparer.OrdinalIgnoreCase);

    public static string? FindInPath(string fileName)
    {
        if (_cache.TryGetValue(fileName, out var cached))
            return cached;

        var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        var pathExt = Environment.GetEnvironmentVariable("PATHEXT") ?? ".EXE;.CMD;.BAT;.COM";
        var extensions = pathExt.Split(';', StringSplitOptions.RemoveEmptyEntries);

        bool hasExt = Path.HasExtension(fileName);

        foreach (var dir in pathEnv.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                if (hasExt)
                {
                    var full = Path.Combine(dir.Trim(), fileName);
                    if (File.Exists(full))
                    {
                        _cache[fileName] = full;
                        return full;
                    }
                }
                else
                {
                    foreach (var ext in extensions)
                    {
                        var full = Path.Combine(dir.Trim(), fileName + ext);
                        if (File.Exists(full))
                        {
                            _cache[fileName] = full;
                            return full;
                        }
                    }
                }
            }
            catch
            {
                // ignore invalid path entries
            }
        }

        _cache[fileName] = null;
        return null;
    }

    public static string? GetRuntimeForType(JobType type)
    {
        return type switch
        {
            JobType.JavaScript => "node",
            JobType.Python => "python",
            JobType.PowerShell => "powershell",
            _ => null
        };
    }

    public static bool IsRuntimeAvailable(JobType type, out string? runtimeName)
    {
        runtimeName = GetRuntimeForType(type);
        if (runtimeName == null) return true;
        return FindInPath(runtimeName) != null;
    }

    public static void ClearCache() => _cache.Clear();
}
